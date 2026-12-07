"""Run annual native ED models and reconstruct complete-window chair occupancy."""
import argparse
from collections import defaultdict
from hashlib import sha256
import json
from pathlib import Path
from statistics import mean
from tempfile import TemporaryDirectory

from verify_native_ed import execute, num

HERE = Path(__file__).resolve().parent
AREA = HERE / "annual-shifts"
MEASURE_START = 28 * 24 * 3600
MEASURE_END = 2 * MEASURE_START
WAIT_KEYS = {"external":["ext"], "internal":["exam_wait","diag_wait","bed_wait"]}


def time(row):
    return float(row["Time (s)"])


def part(row):
    return int(row["Part"])


def during(t):
    return MEASURE_START < t <= MEASURE_END


def cohort(entries):
    return {part(row):row for row in entries if during(num(row,"Arrived"))}


def occupancy(logs, keys, capacity):
    """Pair episodes, then sweep integration and peaks across all measured clocks."""
    events = defaultdict(lambda:[0,0])
    episodes = standing_episodes = overlapping = 0
    exposed, standing_people = set(), set()
    by_phase = {}
    for key in keys:
        starts = {part(row):row for row in logs[key+"entry"]}
        ends = {part(row):row for row in logs[key+"exit"]}
        assert len(starts)==len(logs[key+"entry"]) and len(ends)==len(logs[key+"exit"])
        assert starts.keys()==ends.keys(), (key,len(starts),len(ends))
        attempts = overflows = 0
        for patient, start in starts.items():
            end = ends[patient]
            ahead, after = time(start), time(end)
            seated = int(num(start,"ChairSeated"))
            assert after >= ahead and seated == num(end,"ChairSeated") and seated in (0,1)
            if during(ahead):
                episodes += 1
                attempts += 1
                exposed.add(patient)
                if not seated:
                    standing_episodes += 1
                    overflows += 1
                    standing_people.add(patient)
            left, right = max(MEASURE_START,ahead), min(MEASURE_END,after)
            if right > left:
                events[left][1-seated] += 1
                events[right][1-seated] -= 1
                overlapping += 1
        by_phase[key] = {"offers":attempts,"standing_episodes":overflows}
    occupied = standing = peak = overflow_peak = total_peak = 0
    seated_seconds = overflow_seconds = 0.0
    cursor = MEASURE_START
    for t, (seated_delta,standing_delta) in sorted(events.items()):
        span = t-cursor
        seated_seconds += span*occupied
        overflow_seconds += span*standing
        occupied += seated_delta
        standing += standing_delta
        assert 0 <= occupied <= capacity and standing >= 0
        peak = max(peak,occupied)
        overflow_peak = max(overflow_peak,standing)
        total_peak = max(total_peak,occupied+standing)
        cursor = t
    assert occupied == standing == 0
    return {
        "chairs_available":capacity,"peak_occupied_chairs":peak,
        "peak_total_waiting_patients":total_peak,
        "peak_standing_patients":overflow_peak,"waiting_episodes_entered":episodes,
        "patients_with_waiting_episode":len(exposed),
        "standing_episodes_entered":standing_episodes,
        "patients_with_standing_episode":len(standing_people),
        "standing_person_minutes_in_window":overflow_seconds/60,
        "time_weighted_mean_seated_patients":seated_seconds/(MEASURE_END-MEASURE_START),
        "episodes_overlapping_window_with_positive_wait":overlapping,
        "phases":by_phase,
    }


def service(logs, expected):
    arrivals = {part(row):row for name in ("Walkarrival","Ambarrival")
                for row in logs[name] if during(time(row))}
    assert len(arrivals) == expected
    assert sum(len(logs[name]) for name in ("Walkarrival","Ambarrival")) == 2*expected
    contacts, departures = cohort(logs["attended"]), cohort(logs["outcomes"])
    assert departures.keys() <= contacts.keys() <= arrivals.keys()
    summary = {}
    for priority in range(1,6):
        waits = [row for row in contacts.values() if num(row,"Acuity")==priority]
        los = [num(row,"LOS")/3600 for row in departures.values() if num(row,"Acuity")==priority]
        demand = sum(num(row,"Acuity")==priority for row in arrivals.values())
        result = {
            "arrivals":demand,"first_doctor_contact_observed":len(waits),"completed_visits":len(los),
            "mean_door_to_first_doctor_minutes":mean(num(row,"DoctorWait")/60 for row in waits),
            "mean_completed_visit_los_hours":mean(los),
        }
        if priority == 1:
            immediate = sum(abs(num(row,"DoctorWait")) <= 1e-6 for row in waits)
            ready = sum(abs(num(row,"DoctorFirst")-num(row,"UrgentReady")) <= 1e-6 for row in waits)
            result.update(door_immediate_count=immediate,door_immediate_fraction=immediate/demand,
                          resuscitation_ready_immediate_count=ready,
                          resuscitation_ready_immediate_fraction=ready/demand)
        if priority in (2,3,4):
            limit = {2:30,3:60,4:360}[priority]
            criterion = (lambda x:x<limit) if priority==4 else (lambda x:x<=limit)
            count = sum(criterion(num(row,"DoctorWait")/60) for row in waits)
            result.update(target_limit_minutes=limit,within_target_count=count,within_target_fraction=count/demand)
        summary[f"P{priority}"] = result
    inputs = sorted((time(row),num(row,"Acuity"),num(row,"Ambulance"),num(row,"BedFlag"),
                     num(row,"BloodFlag"),num(row,"XrayFlag"),num(row,"StayHours"))
                    for row in arrivals.values())
    outcomes = sorted((num(row,"Arrived"),num(row,"Acuity"),num(row,"DoctorFirst"),num(row,"LOS"))
                      for row in departures.values())
    return summary, inputs, outcomes


def sha(path):
    return sha256(path.read_bytes()).hexdigest()


def verify_geometry(doc):
    layout = doc["animation"]["workspace2d"]
    travel = {e["id"] for e in doc["simulation"]["elements"] if e["type"]=="travel"}
    bindings = [p["TravelId"] for p in layout["Paths"]]
    assert len(bindings)==len(set(bindings)) and set(bindings)==travel
    points = [i["Position"] for i in layout["Items"]]
    for path in layout["Paths"]:
        assert len(path["Points"]) >= 2 and path["Points"][0] != path["Points"][-1]
        points.extend(path["Points"])
    for area in layout.get("Areas", []):
        points.extend((area["First"],area["Second"]))
    for wall in layout.get("Walls", []):
        points.extend((wall["Start"],wall["End"]))
    assert all(type(p[k]) in (int,float) and 0 <= p[k] <= 100 for p in points for k in ("X","Y"))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("worker",type=Path)
    parser.add_argument("--models",type=Path,default=AREA)
    parser.add_argument("--keep-csv",type=Path)
    args = parser.parse_args()
    worker = args.worker.resolve()
    manifest = json.loads((args.models/"annual-shift-inputs.json").read_text(encoding="utf-8"))
    application = {name:sha(worker.with_name(name)) for name in
                   ("LineSimulator.Worker.dll","LineSimulator.Model.dll","LineSimulator.Engine.dll")}
    result = {"worker_sha256":sha(worker),"worker_assembly_sha256":application,
              "scenario_inputs_sha256":sha(args.models/"annual-shift-inputs.json"),
              "measured_window_seconds":[MEASURE_START,MEASURE_END],"runs":{}}
    comparison = {}
    with TemporaryDirectory(prefix="iise-annual-ed-") as temp:
        work = args.keep_csv.resolve() if args.keep_csv else Path(temp)
        work.mkdir(parents=True,exist_ok=True)
        for name, plan in manifest.items():
            path = args.models/name
            doc, run, logs = execute(path,worker,work)
            assert run["PartsIn"] == run["PartsOut"]+run["PartsInside"]
            assert doc["simulation"]["run"]["scheduleClockStart"] == plan["simulation_clock_start"]
            verify_geometry(doc)
            clinical, demand, exits = service(logs,plan["cohort_arrivals"])
            chairs = {zone:occupancy(logs,phases,
                        plan["external_chairs" if zone=="external" else "internal_chairs"])
                      for zone,phases in WAIT_KEYS.items()}
            result["runs"][name] = {
                "model_sha256":sha(path),"inputs":plan,"per_acuity":clinical,"chairs":chairs,
                "completed_visits":sum(row["completed_visits"] for row in clinical.values()),
                "clinic_first_doctor_contacts":sum(row["first_doctor_contact_observed"] for row in clinical.values()),
                "mean_los_hours_all_completed_visits":(
                    sum(row["mean_completed_visit_los_hours"]*row["completed_visits"] for row in clinical.values())
                    /sum(row["completed_visits"] for row in clinical.values())),
            }
            if plan["year"]==5:
                comparison[name] = (demand,exits)
            print(name,plan["cohort_arrivals"],chairs["external"]["peak_occupied_chairs"],
                  chairs["internal"]["peak_occupied_chairs"],
                  chairs["external"]["standing_episodes_entered"],chairs["internal"]["standing_episodes_entered"],
                  [round(clinical[p].get("within_target_fraction",0)*100,2) for p in ("P2","P3")],flush=True)
    baseline = comparison["ed-shifts-year-5.model"]
    for variant in ("footprint", "seating-stress"):
        scenario = comparison[f"ed-shifts-year-5-{variant}.model"]
        assert baseline[0]==scenario[0], "Year-five models must have identical patient arrivals."
        assert baseline[1]==scenario[1], "Chair availability unexpectedly changed clinical throughput or care timing."
    stress = result["runs"]["ed-shifts-year-5-seating-stress.model"]["chairs"]
    assert all(zone["standing_episodes_entered"]>0 for zone in stress.values())
    result["same_year_5_demand_and_patient_outcomes_in_both_seating_tests"] = True
    (args.models/"annual-shift-results.json").write_text(json.dumps(result,indent=2)+"\n",encoding="utf-8")


if __name__ == "__main__":
    main()
