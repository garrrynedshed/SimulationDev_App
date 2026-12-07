"""Derive and independently score the ED Year 5 native layout-study fixture."""
import argparse
from base64 import b64decode
from collections import Counter
from contextlib import contextmanager
from hashlib import sha256
from itertools import product
import json
from pathlib import Path
from struct import unpack
from tempfile import TemporaryDirectory

from run_shift_ed import during
from verify_native_ed import execute, num

HERE = Path(__file__).resolve().parent
DEFAULT_MODEL = HERE/"annual-shifts"/"ed-shifts-year-5.model"
DEFAULT_OUT = HERE/"layout-optimization"
LEGS = {
    "Entrance and ticket to external waiting": ("walk_entry","external_wait"),
    "External waiting to triage": ("external_wait","triage"),
    "Ambulance approach and dock": ("approach","dock"),
    "Triage to internal waiting": ("triage","internal_wait"),
    "Dock to internal waiting": ("dock","internal_wait"),
    "Triage to resuscitation": ("triage","resuscitation"),
    "Triage to urgent beds": ("triage","urgent"),
    "Dock to resuscitation": ("dock","resuscitation"),
    "Dock to urgent beds": ("dock","urgent"),
    "Waiting to examination": ("internal_wait","exam"),
    "Exam to internal waiting": ("exam","internal_wait"),
    "Nurse escort to X-ray": ("exam","xray"),
    "X-ray to internal waiting": ("xray","internal_wait"),
    "Waiting to diagnosis room": ("internal_wait","exam"),
    "Internal waiting to ED bed": ("internal_wait","boarding"),
    "Exam to public exit": ("exam","public_exit"),
    "Resuscitation to ED boarding beds": ("resuscitation","boarding"),
    "Resuscitation to ambulance dock": ("resuscitation","dock"),
    "Urgent treatment to ED boarding beds": ("urgent","boarding"),
    "ED bed to internal ward transfer": ("boarding","ward_exit"),
    "ED bed to public exit": ("boarding","public_exit"),
    "Diagnosis to internal bed waiting": ("exam","internal_wait"),
}
FIXED = [
    ("walk_entry","Public entry",(11.5,13.8,3.0,4.2)),
    ("external_wait","External waiting",(4.5,24.3,11.0,18.4)),
    ("triage","Triage suite",(16.9,15.8,8.2,22.1)),
    ("approach","Ambulance approach",(74.1,81.1,4.4,16.4)),
    ("dock","Ambulance dock",(46.2,66.0,30.9,7.1)),
    ("resuscitation","P1 resuscitation",(77.0,23.7,9.3,18.0)),
    ("urgent","P2 urgent care",(54.7,26.7,10.5,25.7)),
    ("boarding","Boarding bed zone",(60.4,9.0,33.5,7.1)),
    ("xray","X-ray suite",(28.7,19.7,7.5,13.6)),
    ("public_exit","Public discharge exit",(25.9,3.3,2.2,5.1)),
    ("ward_exit","Internal ward transfer",(30.3,2.1,6.7,5.9)),
]
MOVABLE = [
    ("internal_wait","Internal seating module",16.0,16.0,2.5,[
        ("wait_current","Current waiting footprint",(17.4,47.3,16.0,16.0)),
        ("wait_east","Waiting module east",(19.5,47.3,16.0,16.0)),
        ("wait_northeast","Waiting module northeast",(19.5,46.2,16.0,16.0)),
    ]),
    ("exam","Pooled examination module",9.0,22.0,2.0,[
        ("exam_current","Current exam footprint",(42.3,27.8,9.0,22.5)),
        ("exam_west","Exam module west",(41.7,27.8,9.0,22.5)),
        ("exam_southwest","Exam module southwest",(41.7,30.2,9.0,22.5)),
    ]),
]


def sha(path):
    return sha256(path.read_bytes()).hexdigest()


def write_json(path, data):
    path.write_text(json.dumps(data,indent=2,ensure_ascii=False)+"\n",encoding="utf-8")


def instrument(doc):
    elements = doc["simulation"]["elements"]
    by_name = {e["name"]:e["id"] for e in elements if e["type"]=="travel"}
    if set(by_name)!=LEGS.keys():
        raise ValueError(f"Travel path names changed. Inspect {set(by_name)^LEGS.keys()}.")
    max_id = max(int(e["id"][1:]) for e in elements)
    records = {name:f"travel{i:02d}" for i,name in enumerate(LEGS,1)}
    insert = {by_name[name]:f"e{max_id+i}" for i,name in enumerate(LEGS,1)}
    for element in elements:
        element["to"] = [insert.get(target,target) for target in element["to"]]
    for name,key in records.items():
        destination = by_name[name]
        elements.append(dict(id=insert[destination],type="collection",
                             name=f"Cohort observer: {name}",x=40,y=3000,
                             to=[destination],values=dict(csvFile=f"layoutstudy-{key}.csv",
                             columns="Arrived\nAcuity\nAmbulance",csvRepeats="all",csvStyle="standard")))
    return records


@contextmanager
def run_both(source, worker):
    with TemporaryDirectory(prefix="iise-ed-layout-") as tmp:
        temporary = Path(tmp)
        raw = json.loads(source.read_text(encoding="utf-8"))
        _, baseline_run, baseline_logs = execute(source,worker,temporary)
        records = instrument(raw)
        observed_file = temporary/"ed-observed-travel.model"
        write_json(observed_file,raw)
        _, observed_run, observed_logs = execute(observed_file,worker,temporary)
        assert observed_run["PartsIn"]==baseline_run["PartsIn"]
        assert observed_run["PartsOut"]==baseline_run["PartsOut"]
        assert observed_run["PartsInside"]==baseline_run["PartsInside"]
        for event_name in ("Walkarrival","Ambarrival","attended","outcomes"):
            assert observed_logs[event_name]==baseline_logs[event_name], event_name
        layout = raw["animation"]["workspace2d"]
        image = b64decode(layout["FloorPlan"],validate=True)
        assert image.startswith(b"\x89PNG\r\n\x1a\n") and image[12:16] == b"IHDR"
        width,height = unpack(">II",image[16:24])
        assert abs(layout["PlanAspectRatio"]-width/height)<1e-9
        yield observed_logs, records, {
            "embedded_plan_sha256":sha256(image).hexdigest(),
            "bitmap_width_pixels":width,"bitmap_height_pixels":height,
            "plan_aspect_ratio":layout["PlanAspectRatio"],
        }


def observed_flows(logs, records):
    cohort = {int(row["Part"]):row for key in ("Walkarrival","Ambarrival") for row in logs[key]
              if during(num(row,"Time (s)"))}
    completed = {int(row["Part"]):row for row in logs["outcomes"] if during(num(row,"Arrived"))}
    assert completed.keys()==cohort.keys()
    counts = Counter()
    detail = {}
    for name,key in records.items():
        selected = [row for row in logs[key] if during(num(row,"Arrived"))]
        assert all(int(row["Part"]) in cohort for row in selected)
        assert all(num(row,"Time (s)")>=num(row,"Arrived") for row in selected)
        leg = LEGS[name]
        counts[leg] += len(selected)
        detail[name] = {
            "from":leg[0],"to":leg[1],"trips":len(selected),
            "walk_in_trips":sum(num(row,"Ambulance")==0 for row in selected),
            "ambulance_arrival_trips":sum(num(row,"Ambulance")==1 for row in selected),
        }
    walk_count = sum(num(row,"Ambulance")==0 for row in cohort.values())
    assert counts[("walk_entry","external_wait")]==walk_count
    assert counts[("approach","dock")]==len(cohort)-walk_count
    assert counts[("exam","xray")]==counts[("xray","internal_wait")]
    assert counts[("exam","xray")]==sum(num(row,"ScanStart") is not None for row in completed.values())
    departures = sum(counts[pair] for pair in (
        ("resuscitation","dock"),("exam","public_exit"),("boarding","public_exit"),("boarding","ward_exit")))
    assert departures==len(cohort)
    result = {
        "measured_arrivals":len(cohort),"walk_in":walk_count,"ambulance_arrivals":len(cohort)-walk_count,
        "completed_visits_after_drain":len(completed),"arrival_cutoff_hours":[672,1344],"cohort_drain_hours":168,
        "timed_patient_trips":sum(counts.values()),"native_travel_blocks":len(LEGS),
        "directed_department_pairs":len([n for n in counts.values() if n]),
        "trips_from_each_native_block":detail,
    }
    return counts,result


def make_study(counts, aspect):
    slots, units = [], []

    def add_slot(code,name,dimensions):
        slots.append(dict(zip(("id","name","x","y","width","height"),(code,name,*dimensions))))

    for ident,name,rect in FIXED:
        slot = ident+"_current"
        add_slot(slot,name,rect)
        units.append(dict(id=ident,name=name,currentSlot=slot,fixed=True,allowedSlots=[slot],
                          minWidth=rect[2],minHeight=rect[3],minArea=round(rect[2]*rect[3]/100,8)))
    for ident,name,w,h,area,alternatives in MOVABLE:
        for code,label,rect in alternatives:
            add_slot(code,label,rect)
        units.append(dict(id=ident,name=name,currentSlot=alternatives[0][0],fixed=False,
                          allowedSlots=[row[0] for row in alternatives],minWidth=w,minHeight=h,minArea=area))
    return dict(version=1,name="ED Year 5 | INDU 421 centroid screening",planAspectRatio=aspect,
                slots=slots,departments=units,
                flows=[dict(zip(("from","to","trips"),(*key,count)))
                       for key,count in sorted(counts.items()) if count])


def independent_search(study):
    rects = {slot["id"]:slot for slot in study["slots"]}
    specs = study["departments"]
    aspect = study["planAspectRatio"]

    def bounds(slot):
        return slot["x"],slot["y"],slot["x"]+slot["width"],slot["y"]+slot["height"]

    def valid(candidate):
        selected = list(candidate.values())
        if len(set(selected))!=len(selected):
            return False
        for d in specs:
            slot = rects[candidate[d["id"]]]
            l,t,r,b = bounds(slot)
            if not (0<=l<r<=100 and 0<=t<b<=100 and slot["width"]>=d["minWidth"]
                    and slot["height"]>=d["minHeight"] and slot["width"]*slot["height"]/100+1e-9>=d["minArea"]):
                return False
        for i,a in enumerate(selected):
            al,at,ar,ab = bounds(rects[a])
            for b in selected[:i]:
                bl,bt,br,bb = bounds(rects[b])
                if min(ar,br)>max(al,bl) and min(ab,bb)>max(at,bt):
                    return False
        return True

    def distance(a,b):
        xa,ya,ra,ba = bounds(rects[a])
        xb,yb,rb,bb = bounds(rects[b])
        return abs((ra+xa-rb-xb)/2)+abs((ba+ya-bb-yb)/2)/aspect

    candidates = []
    for assigned in product(*(d["allowedSlots"] for d in specs)):
        assignment = dict(zip((d["id"] for d in specs),assigned))
        if not valid(assignment):
            continue
        score = sum(edge["trips"]*distance(assignment[edge["from"]],assignment[edge["to"]])
                    for edge in study["flows"])
        candidates.append(dict(total=score,assignment=assignment))
    current = {d["id"]:d["currentSlot"] for d in specs}
    starting = next(item for item in candidates if item["assignment"]==current)
    best = min(candidates,key=lambda row:row["total"])
    improvements = []
    for edge in study["flows"]:
        a,b,trips = edge["from"],edge["to"],edge["trips"]
        before = distance(current[a],current[b])
        after = distance(best["assignment"][a],best["assignment"][b])
        improvements.append(dict(edge,before_distance=before,after_distance=after,
                                 reduction=trips*(before-after)))
    improvements.sort(key=lambda row:abs(row["reduction"]),reverse=True)
    delta = starting["total"]-best["total"]
    assert abs(sum(row["reduction"] for row in improvements)-delta)<1e-7
    return {
        "unit":"trip·plan-width-unit (width 100, image aspect ratio preserved)",
        "method":"Directed trips × rectilinear distance between approved rectangular slot centroids",
        "candidates_tested":len(candidates),"all_feasible_candidate_scores":candidates,
        "baseline":starting,"optimum_over_approved_slots":best,
        "score_reduction":delta,"score_reduction_percent":100*delta/starting["total"],
        "directed_leg_deltas":improvements,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("worker",type=Path)
    parser.add_argument("--source-model",type=Path,default=DEFAULT_MODEL)
    parser.add_argument("--output",type=Path,default=DEFAULT_OUT)
    args = parser.parse_args()
    worker = args.worker.resolve()
    with run_both(args.source_model,worker) as (logs,records,plan):
        transitions, cohort = observed_flows(logs,records)
    study = make_study(transitions,plan["plan_aspect_ratio"])
    comparison = independent_search(study)
    args.output.mkdir(exist_ok=True,parents=True)
    fixture = args.output/"ed-year-5.layout-study.json"
    write_json(fixture,study)
    evidence = dict(
        source_model=args.source_model.name,source_model_sha256=sha(args.source_model),
        worker_assemblies_sha256={name:sha(worker.with_name(name)) for name in
            ("LineSimulator.Worker.dll","LineSimulator.Model.dll","LineSimulator.Engine.dll")},
        layout_study_sha256=sha(fixture),floor_plan=plan,cohort=cohort,independent_scorer=comparison,
        preservation="Original vs observer-instrumented worker runs matched exact arrival, first-doctor and outcome records.")
    write_json(args.output/"ed-layout-evidence.json",evidence)
    print(cohort["measured_arrivals"],cohort["timed_patient_trips"],cohort["directed_department_pairs"])
    print(comparison["baseline"]["total"],comparison["optimum_over_approved_slots"]["total"],
          comparison["score_reduction_percent"],comparison["candidates_tested"])
    print(comparison["directed_leg_deltas"][:6])


if __name__ == "__main__":
    main()
