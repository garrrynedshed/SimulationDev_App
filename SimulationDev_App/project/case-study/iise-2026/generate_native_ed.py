"""Generate self-contained LineSimulator ED study and quick-playback models."""
import argparse
import base64
from collections import Counter
from copy import deepcopy
from datetime import timedelta
import json
from pathlib import Path

from run_app_screens import PERIOD_SECONDS, indexed, projected_rows, read_rows


HERE = Path(__file__).resolve().parent
XY = {
    "walk": (12, 16), "external": (11, 35), "triage": (21, 33), "dock": (76, 73), "ambulance": (76, 88),
    "waiting": (27, 54), "hall": (37, 40), "exam": (46, 39),
    "xray": (31, 25), "ward": (60, 14), "urgent": (60, 40),
    "resus": (81, 33), "exit": (27, 8), "ward_exit": (33, 5), "transfer": (68, 73),
    "nurse_desk": (93, 56),
    "external_seat": (8, 31), "external_stand": (14, 38),
    "internal_seat": (22, 56), "internal_stand": (33, 59),
}


def point(xy):
    return {"X": xy[0], "Y": xy[1]}


def clinical_floor_areas():
    """Named areas traced on the case plan, in percent from its top-left corner."""
    regions = [
        ("external-waiting", "External waiting", (4.1, 23.9), (16.6, 43.8)),
        ("triage", "Triage", (16.5, 8.0), (25.8, 37.8)),
        ("xray", "X-ray", (28.3, 19.5), (36.7, 33.6)),
        ("p4-p5", "P4–P5", (41.2, 26.3), (52.6, 53.6)),
        ("p2-p3", "P2–P3", (54.4, 26.3), (65.8, 53.6)),
        ("p1", "P1", (67.5, 23.0), (86.8, 57.8)),
        ("resuscitation", "Resuscitation", (76.8, 23.0), (86.8, 42.0)),
        ("beds", "ED beds", (38.0, 7.8), (95.4, 16.9)),
        ("ambulance-dock", "Ambulance dock", (45.2, 65.4), (78.2, 74.0)),
    ]
    return [dict(Id="ed-area-"+key, Name=name, First=point(first), Second=point(second))
            for key, name, first, second in regions]


def seconds(value):
    return {"value": value, "unit": "s"}


class Model:
    def __init__(self, prefix, hours, warmup, repeats, replay_cycles=None):
        self.prefix = prefix
        self.parameters = dict(hours=hours, warmup=warmup, repeats=repeats, seed=2026)
        self.elements = {}
        self.lanes = Counter()
        self.paths = []
        self.items = []
        self.variables = []
        self.attributes = set()
        self.replay_cycles = replay_cycles

    def add(self, key, name, typ, values, to, lane, **extra):
        if key in self.elements:
            raise ValueError(key)
        column = self.lanes[lane]
        self.lanes[lane] += 1
        self.elements[key] = dict(name=name, type=typ, x=40+205*column, y=60+145*lane,
                                  values=values, to=to, **extra)
        return key

    def resource(self, key, name, count):
        return self.add(key, name, "resource", {"count": count}, [], 11)

    def assign(self, key, name, statements, to, lane):
        self.attributes.update(line.partition("=")[0].strip() for line in statements
                               if not line.startswith("ReplayCount"))
        return self.add(key, name, "assign", {"lines": "\n".join(statements)}, [to], lane)

    def process(self, key, name, pool, duration, to, lane, *, units=1, other=None,
                priority="Acuity", start=None, interruptible=False, preempts=False, position=None):
        values = dict(resource=pool, work=seconds(duration), workVaries="formula", priority=priority)
        if units != 1:
            values["units"] = units
        if other:
            values["additionalResources"] = {other: 1}
        if start:
            self.attributes.add(start)
            values["startTimeAttribute"] = start
        if interruptible:
            values["interruptible"] = "yes"
        if preempts:
            values["preemption"] = "interrupt"
        self.add(key, name, "process", values, [to], lane)
        if position:
            self.place(key, name, position)
        return key

    def decide(self, key, name, condition, yes, no, lane):
        return self.add(key, name, "decide", dict(decideMode="formula", condition=condition), [yes, no], lane)

    def seize(self, key, name, pool, to, lane, position=None):
        self.add(key, name, "seize", dict(resource=pool, priority="Acuity"), [to], lane)
        if position:
            self.place(key, name, position, "Buffer")
        return key

    def release(self, key, name, pool, to, lane):
        return self.add(key, name, "release", dict(resource=pool), [to], lane)

    def travel(self, key, name, duration, route, to, lane):
        self.add(key, name, "travel", dict(travelTime=seconds(duration)), [to], lane)
        self.paths.append((key, name, [XY[p] if isinstance(p, str) else p for p in route]))
        return key

    def collect(self, key, name, columns, to, lane, position=None):
        self.add(key, name, "collection", dict(csvFile=f"{self.prefix}-{key}.csv",
                 columns="\n".join(columns), csvRepeats="all", csvStyle="standard"), [to], lane)
        if position:
            self.place(key, name, position, "Part")
        return key

    def place(self, key, label, position, symbol="Station"):
        self.items.append((key, label, XY[position], symbol))

    def source(self, key, name, rows, origin, route, lane):
        # A saturated source supplies one scheduled event at a time. The station is an
        # arrival clock. Its service times do not represent a patient-care activity.
        self.variables.append(f"variable ReplayCount{key} number = 0")
        self.add(key, name, "create", dict(arrivals="always", interval=seconds(None)), [key+"index"], lane)
        self.assign(key+"index", name+" replay row", [f"ReplayCount{key} = ReplayCount{key}+1",
                    f"ReplaySerial = ReplayCount{key}", f"ReplayIndex = 1+MOD(ReplaySerial-1,{len(rows)})"],
                    key+"clock", lane)
        previous = 0
        times = []
        for row in rows:
            micros = round((row[1]-origin).total_seconds()*1e6)
            previous = max(previous+1, micros)
            times.append(previous)
        assert times[-1] < PERIOD_SECONDS * 1e6
        gaps = [PERIOD_SECONDS+(times[0]-times[-1])/1e6,
                *((b-a)/1e6 for a,b in zip(times,times[1:]))]
        clock = f"IF(ReplaySerial=1,{times[0]/1e6},{indexed(gaps)})"
        if self.replay_cycles is not None:
            clock = f"IF(ReplaySerial>{len(rows)*self.replay_cycles},{PERIOD_SECONDS},{clock})"
        self.add(key+"clock", name+" arrival clock", "station",
                 dict(cycle=seconds(clock), cycleVaries="formula", breakdownEvery=seconds(None),
                      repair=seconds(None), changeoverEvery=None, changeover=seconds(None),
                      changeoverVaries="same"), [key+"tags"], lane, breakdowns=False, changeovers=False)
        self.assign(key+"tags", name+" patient attributes", [
            "Arrived = TimeNow", f"Acuity = {indexed([row[2][1:] for row in rows])}",
            f"StayHours = {indexed([row[3] for row in rows])}",
            f"Ambulance = {int(rows[0][4])}",
            f"BloodFlag = {indexed([int(row[6]) for row in rows])}",
            f"XrayFlag = {indexed([int(row[7]) for row in rows])}",
            f"BedFlag = {indexed([int(row[5]) for row in rows])}",
            "Discharged = 0", "ExternalTransfer = 0", "Deteriorations = 0", "NursingRounds = 0",
        ], key+"arrival", lane)
        self.collect(key+"arrival", name+" arrivals", ["Acuity", "Ambulance", "BloodFlag", "XrayFlag",
                     "BedFlag", "StayHours"], route, lane, "ambulance" if rows[0][4] else "walk")

    def export(self, trace_sources, clinical_objects=False):
        ids = {key: f"e{i}" for i, key in enumerate(self.elements, 1)}
        output = []
        for key, base in self.elements.items():
            e = deepcopy(base)
            values = e["values"]
            if "resource" in values:
                values["resource"] = ids[values["resource"]]
            if "additionalResources" in values:
                values["additionalResources"] = "\n".join(
                    ids[p] if n == 1 else f"{ids[p]}:{n}" for p,n in values["additionalResources"].items())
            e["to"] = [ids[n] for n in e["to"]]
            output.append({"id": ids[key], **e})
        reference = json.loads((HERE/"ed-floor-plan-walkthrough.model").read_text(encoding="utf-8"))
        layout = reference["animation"]["workspace2d"]
        layout["Items"] = [dict(Id=ids[key], ElementId=ids[key], Label=label, Symbol=symbol,
                                Position=point(xy), AnchorOnly=True)
                           for key,label,xy,symbol in self.items]
        layout["Paths"] = [dict(Id=f"path-{key}", Label=label, Points=[point(p) for p in route], TravelId=ids[key])
                           for key,label,route in self.paths]
        if clinical_objects:
            layout["Areas"].extend(clinical_floor_areas())
            layout["SourceImages"] = {}
            layout["EdObjects"] = {
                "BedResourceId": ids["beds"], "BedAnchorId": ids["bed_time"],
                "ScanProcessId": ids["scan"], "BloodProcessId": ids["blood_draw"],
                "WalkInSourceId": ids["Walk"], "AmbulanceSourceId": ids["Amb"],
            }
        else:
            layout["SourceImages"] = {ids[key]: marker(color, glyph) for key,(color,glyph) in trace_sources.items()}
        run = dict(declarations="\n".join([*self.variables,
                   *(f"attribute {key} number" for key in sorted(self.attributes))]), **self.parameters)
        return dict(format="line-simulator-model", version=1, simulation=dict(run=run, elements=output),
                    animation=dict(workspace2d=layout))


def marker(color, glyph):
    """Build a small PNG patient marker with the Python standard library."""
    import struct
    import zlib

    def chunk(name, data):
        return struct.pack(">I", len(data))+name+data+struct.pack(">I", zlib.crc32(name+data))

    strokes = {
        "W": ["10001", "10001", "10001", "10101", "10101", "11011", "10001"],
        "A": ["00100", "01010", "10001", "10001", "11111", "10001", "10001"],
    }[glyph]
    side = 24
    rows = bytearray()
    for y in range(side):
        rows.append(0)
        for x in range(side):
            distance = (x-11.5)**2+(y-11.5)**2
            if distance > 119:
                rgba = (0,0,0,0)
            elif distance > 78 or (7 <= x < 17 and 5 <= y < 19 and strokes[(y-5)//2][(x-7)//2] == "1"):
                rgba = (255,255,255,255)
            else:
                rgba = (*color,255)
            rows.extend(rgba)
    png = b"\x89PNG\r\n\x1a\n"+chunk(b"IHDR", struct.pack(">IIBBBBB", side,side,8,6,0,0,0))
    png += chunk(b"IDAT",zlib.compress(rows))+chunk(b"IEND",b"")
    return base64.b64encode(png).decode()


def create_ed(rows, prefix, *, doctors, nurses, rooms, beds, triage, p1_team, hours, repeats,
              p2_donor_rows=None, warmup=0, replay_cycles=None, configure=None, clinical_objects=False):
    ed = Model(prefix, hours, warmup, repeats, replay_cycles)
    origin = min(row[1] for row in rows)
    ed.resource("doctor", f"Doctors ({doctors})", doctors)
    ed.resource("nurse", f"Shared nurses ({nurses})", nurses)
    ed.place("nurse", "Shared nurses", "nurse_desk", "Operator")
    ed.resource("rooms", f"Examination rooms ({rooms})", rooms)
    ed.resource("beds", f"ED beds ({beds})", beds)
    ed.resource("triageroom", f"Triage positions ({triage})", triage)
    ed.resource("scanner", "X-ray machine (1)", 1)
    ed.resource("timer", "Independent patient clocks", 10000)

    ed.source("Walk", "Walk-in", [row for row in rows if not row[4]], origin, "walkin", 0)
    ed.source("Amb", "Ambulance", [row for row in rows if row[4]], origin, "ambulance", 1)
    ed.travel("walkin", "Entrance and ticket to external waiting", 25,
              ["walk", (15,16), (15,26), "external"], "triage_queue", 0)
    ed.seize("triage_queue", "External waiting for triage position", "triageroom", "triage_walk",
             0, "external")
    ed.travel("triage_walk", "External waiting to triage", 20, ["external",(16,37),"triage"], "triage", 0)
    ed.process("triage", "Triage assessment", "nurse", "UNIFORM(300,900)", "triage_log", 0,
               priority="3", position="triage")
    ed.collect("triage_log", "Walk-in triage completed", ["Arrived", "Acuity", "Ambulance"], "classify_walk", 0)
    ed.release("classify_walk", "Free triage position", "triageroom", "walk_routing", 0)
    ed.decide("walk_routing", "Walk-in urgent?", "Acuity <= 2", "urgent_walk", "walk_wait", 0)
    ed.travel("ambulance", "Ambulance approach and dock", 60, ["ambulance",(74,80),"dock"],
              "classify_amb", 1)
    ed.decide("classify_amb", "Ambulance urgent?", "Acuity <= 2", "urgent_amb", "amb_wait", 1)
    ed.decide("urgent_walk", "Walk-in P1?", "Acuity = 1", "walk_resus", "walk_bed", 0)
    ed.decide("urgent_amb", "Ambulance P1?", "Acuity = 1", "amb_resus", "amb_bed", 1)
    ed.travel("walk_wait", "Triage to internal waiting", 30, ["triage",(19,40),(18,51),"waiting"],
              "waiting", 0)
    ed.travel("amb_wait", "Dock to internal waiting", 85, ["dock",(65,65),(40,62),"waiting"],
              "waiting", 1)
    ed.travel("walk_resus", "Triage to resuscitation", 100, ["triage","hall",(64,22),(79,21),"resus"],
              "p1_ready", 0)
    ed.travel("walk_bed", "Triage to urgent beds", 75, ["triage","hall",(56,38),"urgent"], "p2_ready", 0)
    ed.travel("amb_resus", "Dock to resuscitation", 45, ["dock",(83,63),(88,47),"resus"],
              "p1_ready", 1)
    ed.travel("amb_bed", "Dock to urgent beds", 55, ["dock",(63,62),"urgent"], "p2_ready", 1)
    ed.collect("waiting", "Internal waiting room", ["Acuity"], "exam_room", 2, "waiting")
    ed.seize("exam_room", "Wait for exam room", "rooms", "exam_walk", 2, "waiting")
    ed.travel("exam_walk", "Waiting to examination", 35, ["waiting",(38,53),"exam"], "exam", 2)
    ed.process("exam", "First examination", "doctor", "TRIANGULAR(600,900,1200)", "first_seen", 2,
               start="DoctorFirst", interruptible=True, position="exam")
    ed.decide("blood_required", "Blood test required?", "BloodFlag = 1", "blood_draw", "no_blood", 2)
    ed.process("blood_draw", "Shared nurse blood draw", "nurse", "UNIFORM(240,480)", "lab_ready", 3,
               start="BloodStart", position="exam")
    ed.assign("lab_ready", "Set laboratory result time", ["BloodEnd = TimeNow",
              "LabReady = TimeNow+UNIFORM(3600,10800)"],
              "release_exam", 3)
    ed.assign("no_blood", "No pending laboratory result", ["LabReady = TimeNow"], "release_exam", 2)
    ed.release("release_exam", "Free initial exam room", "rooms", "scan_required", 2)
    ed.decide("scan_required", "X-ray required?", "XrayFlag = 1", "escort", "no_scan_walk", 2)
    ed.travel("no_scan_walk", "Exam to internal waiting", 35, ["exam",(39,52),"waiting"], "results", 2)
    ed.seize("escort", "Wait for shared nurse escort", "nurse", "escort_start", 3, "exam")
    ed.assign("escort_start", "Record nurse escort start", ["EscortStart = TimeNow"], "escort_walk", 3)
    ed.travel("escort_walk", "Nurse escort to X-ray", 70, ["exam","hall",(36,28),"xray"],
              "escort_end", 3)
    ed.assign("escort_end", "Record nurse escort finish", ["EscortEnd = TimeNow"], "escort_done", 3)
    ed.release("escort_done", "Release escort at X-ray", "nurse", "scan", 3)
    ed.process("scan", "X-ray scan, instant result", "scanner", "MAX(1,NORMAL(600,120))",
               "scan_result", 3, start="ScanStart", position="xray")
    ed.assign("scan_result", "Record instantaneous scan result", ["ScanEnd = TimeNow"], "return_walk", 3)
    ed.travel("return_walk", "X-ray to internal waiting", 45, ["xray",(27,38),"waiting"], "results", 3)
    ed.process("results", "Wait for lab and X-ray results", "timer", "MAX(0.001,LabReady-TimeNow)",
               "analysis", 4, position="waiting")
    ed.process("analysis", "Doctor analyzes available results", "doctor", "UNIFORM(600,900)",
               "diagnosis_room", 4, start="AnalysisStart", interruptible=True)
    ed.seize("diagnosis_room", "Wait for diagnosis room", "rooms", "diagnosis_walk", 4, "waiting")
    ed.travel("diagnosis_walk", "Waiting to diagnosis room", 35, ["waiting",(39,54),"exam"],
              "diagnosis", 4)
    ed.process("diagnosis", "Doctor gives diagnosis", "doctor", "MAX(1,NORMAL(780,134.16407865))",
               "release_diagnosis", 4, interruptible=True, position="exam")
    ed.release("release_diagnosis", "Free diagnosis room", "rooms", "p3_admission", 4)
    ed.decide("p3_admission", "P3 requires bed?", "Acuity = 3 AND BedFlag = 1", "p3_bed",
              "discharge_walk", 4)
    ed.seize("p3_bed", "Admitted P3 waits for ED bed", "beds", "p3_bed_walk", 4, "exam")
    ed.travel("p3_bed_walk", "Diagnosis to ED bed", 55, ["exam",(51,23),"ward"], "board_start", 4)
    ed.travel("discharge_walk", "Exam to public exit", 55, ["exam","hall",(27,27),"exit"],
              "leave_home", 4)

    ed.assign("p1_ready", "Record P1 ready at resuscitation", ["UrgentReady = TimeNow"], "p1_bed", 5)
    ed.seize("p1_bed", "P1 requests ED bed", "beds", "p1_care", 5, "resus")
    ed.process("p1_care", "P1 first stabilization", "doctor", "TRIANGULAR(0,0,3600)", "first_seen",
               5, units=p1_team, other="nurse", start="DoctorFirst", preempts=True, position="resus")
    ed.decide("transfer_decision", "Specialized transfer needed?", "UNIFORM(0,1) < 0.05",
              "release_external", "resus_board_walk", 5)
    ed.travel("resus_board_walk", "Resuscitation to ED boarding beds", 50,
              ["resus",(77,23),"ward"], "board_start", 5)
    ed.release("release_external", "Free ED bed for external transfer", "beds", "external_flag", 5)
    ed.assign("external_flag", "Mark specialized transfer", ["ExternalTransfer = 1"], "external_walk", 5)
    ed.travel("external_walk", "Resuscitation to ambulance dock", 65, ["resus",(86,47),"transfer"],
              "finish", 5)
    ed.assign("p2_ready", "Record P2 ready at urgent bed area", ["UrgentReady = TimeNow"], "p2_bed", 6)
    ed.seize("p2_bed", "P2 requests ED bed", "beds", "p2_care", 6, "urgent")
    ed.process("p2_care", "P2 initial treatment", "doctor", "MAX(1,NORMAL(1800,600))", "first_seen",
               6, start="DoctorFirst", interruptible=True, position="urgent")
    ed.travel("urgent_board_walk", "Urgent treatment to ED boarding beds", 40,
              ["urgent",(57,23),"ward"], "board_start", 6)
    ed.assign("first_seen", "Calculate door-to-first doctor wait", ["DoctorWait = DoctorFirst-Arrived"],
              "attended", 10)
    ed.collect("attended", "First doctor contact recorded", ["Arrived", "Acuity", "Ambulance",
               "UrgentReady", "DoctorFirst", "DoctorWait"], "return_nonurgent", 10)
    ed.decide("return_nonurgent", "Routine exam complete?", "Acuity > 2",
              "blood_required", "return_urgent", 10)
    ed.decide("return_urgent", "P1 stabilization complete?", "Acuity = 1",
              "transfer_decision", "urgent_board_walk", 10)

    donors = [row[3] for row in (p2_donor_rows or rows) if row[2]=="P2" and row[5] and row[3]>0]
    assert donors
    ed.assign("board_start", "Set ED stay and internal transfer deadline", [
        f"DonorIndex = MAX(1,MIN({len(donors)},ROUNDUP(UNIFORM(0,{len(donors)}),0)))",
        f"StayHours = IF(Acuity=2 AND StayHours=0,{indexed(donors,'DonorIndex')},StayHours)",
        "WardTransfer = StayHours >= 24",
        "BedDeadline = TimeNow+IF(WardTransfer,TRIANGULAR(1800,5400,14400),StayHours*3600)",
        "NextRound = TimeNow+3600",
        "ClockTarget = MIN(NextRound,BedDeadline)",
    ], "bed_time", 7)
    ed.process("bed_time", "Board in ED bed", "timer", "MAX(0.001,ClockTarget-TimeNow)",
               "time_to_leave", 7, position="ward")
    ed.decide("time_to_leave", "ED stay or transfer deadline reached?", "TimeNow >= BedDeadline",
              "release_board", "round_count", 7)
    ed.assign("round_count", "Record due nursing round", ["NursingRounds = NursingRounds+1"],
              "nursing", 7)
    ed.process("nursing", "Share nurse for hourly bed care", "nurse", "UNIFORM(300,900)",
               "deterioration", 7, position="ward")
    ed.decide("deterioration", "P1 deterioration at hourly review?",
              "Acuity=1 AND TimeNow<BedDeadline AND UNIFORM(0,1)<0.2", "deterioration_count",
              "next_round", 7)
    ed.assign("deterioration_count", "Record restabilization", ["Deteriorations = Deteriorations+1"],
              "restabilize", 8)
    ed.process("restabilize", "P1 repeat stabilization", "doctor", "TRIANGULAR(0,0,3600)",
               "next_round", 8, units=p1_team, other="nurse", preempts=True, position="ward")
    ed.assign("next_round", "Schedule next bedside review", ["NextRound = NextRound+3600",
              "ClockTarget = MIN(NextRound,BedDeadline)"], "bed_time", 8)
    ed.decide("release_board", "Transfer to another ward?", "WardTransfer", "ward_walk",
              "aftercare_walk", 8)
    ed.travel("ward_walk", "ED bed to internal ward transfer", 60, ["ward",(48,18),(37,12),"ward_exit"],
              "release_for_ward", 8)
    ed.release("release_for_ward", "Free transferred patient's ED bed", "beds", "finish", 8)
    ed.travel("aftercare_walk", "ED bed to public exit", 55, ["ward",(42,18),"exit"],
              "release_for_home", 8)
    ed.release("release_for_home", "Free discharged patient's ED bed", "beds", "leave_home", 8)
    ed.assign("leave_home", "Mark discharged home", ["Discharged = 1", "WardTransfer = 0"], "finish", 9)
    ed.assign("finish", "Calculate first-doctor wait and LOS", [
        "DoctorWait = DoctorFirst-Arrived", "LOS = TimeNow-Arrived",
    ], "outcomes", 9)
    ed.collect("outcomes", "Patient outcomes", [
        "Arrived", "Acuity", "Ambulance", "UrgentReady", "DoctorFirst", "DoctorWait", "LOS", "Discharged",
        "ExternalTransfer", "WardTransfer", "Deteriorations", "NursingRounds",
        "BloodStart", "BloodEnd", "LabReady", "EscortStart", "EscortEnd", "ScanStart", "ScanEnd",
        "AnalysisStart",
    ], "exit", 9)
    ed.add("exit", "Leave ED", "dispose", {"countAs":"output"}, [], 9)

    # Initialize outcome fields even on branches that never board.
    for key in ("Walktags","Ambtags"):
        ed.elements[key]["values"]["lines"] += "\nWardTransfer = 0"
    if configure:
        configure(ed)
    return ed.export({"Walk": ((8,114,183),"W"), "Amb": ((194,85,16),"A")}, clinical_objects)


def demo_rows(rows):
    schedule = [
        (0, lambda r: r[2] == "P3" and not r[4] and r[6] and r[7] and not r[5]),
        (25, lambda r: r[2] == "P2" and r[4] and r[5] and r[3]>=24),
        (240, lambda r: r[2] == "P1" and r[4] and 5<=r[3]<8),
        (960, lambda r: r[2] == "P4" and r[4] and r[7] and not r[6]),
        (1020, lambda r: r[2] == "P5" and not r[4] and not r[6] and r[7]),
        (1140, lambda r: r[2] == "P3" and r[4] and r[5] and r[7] and (r[3]<8 or r[3]>=24)),
    ]
    origin = rows[0][1]
    return [(r[0],origin+timedelta(seconds=t),*r[2:]) for t, predicate in schedule
            for r in [next(row for row in rows if predicate(row))]]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("workbook", type=Path)
    parser.add_argument("--year", type=int, choices=range(0, 6),
                        help="Generate one additional planning variant using 4%% compounded annual growth.")
    for cap in ("doctors", "nurses", "rooms", "beds", "triage", "p1-team"):
        parser.add_argument("--" + cap, type=int, help=f"Override {cap} for --year.")
    args = parser.parse_args()
    rows = read_rows(args.workbook)
    baseline = dict(doctors=5,nurses=4,rooms=5,beds=18,triage=1,p1_team=5)
    planning = dict(doctors=6,nurses=3,rooms=5,beds=16,triage=2,p1_team=2)
    models = [
        ("ed-native-current-all-doctor-p1", rows, baseline, 672, 1, 0),
        ("ed-native-year-5", projected_rows(rows), planning, 672, 1, 0),
        ("ed-native-playback", demo_rows(rows), dict(doctors=2,nurses=2,rooms=2,beds=5,triage=1,p1_team=2), 12, 1, 0),
    ]
    if args.year is not None:
        caps = {name: getattr(args,name) if getattr(args,name) is not None else count
                for name,count in planning.items()}
        if min(caps.values()) < 1 or caps["p1_team"] > caps["doctors"]:
            parser.error("Capacities must be positive and the P1 team cannot exceed the doctor pool.")
        models = [(f"ed-native-custom-year-{args.year}", projected_rows(rows, 1.04**args.year),
                   caps, 672, 1, 0)]
    for name, arrivals, resources, hours, repeats, warmup in models:
        model = create_ed(arrivals, name, p2_donor_rows=rows, hours=hours, repeats=repeats,
                          warmup=warmup, **resources)
        target = HERE/f"{name}.model"
        target.write_text(json.dumps(model,indent=2)+"\n", encoding="utf-8")
        print(target.name, len(arrivals), len(model["simulation"]["elements"]),
              len(model["animation"]["workspace2d"]["Paths"]))


if __name__ == "__main__":
    main()
