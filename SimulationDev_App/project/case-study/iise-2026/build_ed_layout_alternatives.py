"""Generate a named ED layout alternatives fixture and independently score its options."""

from copy import deepcopy
from decimal import Decimal
from itertools import product
import json
from pathlib import Path

from build_ed_layout_study import write_json

HERE = Path(__file__).resolve().parent / "layout-optimization"
ORIGINAL = HERE / "ed-year-5.layout-study.json"
FOOTPRINT = dict(id="exam_south_clearance",name="Exam module with more south clearance",
                 x=41.7,y=30.2,width=9.1,height=22.0)
OPTION_PROJECT = HERE / "ed-year-5.layout-alternatives.json"
SCOREBOOK = HERE / "ed-layout-alternatives-expected.json"


def score(study, placements):
    rects = {slot["id"]:slot for slot in study["slots"]}
    aspect = Decimal(str(study["planAspectRatio"]))
    distance_precision = Decimal("0.000000001")

    def center(slot):
        return [Decimal(str(slot[axis]))+Decimal(str(slot[span]))/2
                for axis,span in (("x","width"),("y","height"))]

    contributors = {}
    for flow in study["flows"]:
        a,b = flow["from"],flow["to"]
        ax,ay = center(rects[placements[a]])
        bx,by = center(rects[placements[b]])
        distance = (abs(ax-bx)+abs(ay-by)/aspect).quantize(distance_precision)
        contributors[(a,b)] = distance*flow["trips"]
    return sum(contributors.values()),contributors


def validate(study, placements):
    rects = {slot["id"]:slot for slot in study["slots"]}
    selected = []
    for d in study["departments"]:
        slot_id = placements[d["id"]]
        assert slot_id in d["allowedSlots"]
        assert not d["fixed"] or slot_id == d["currentSlot"]
        slot = rects[slot_id]
        left,top,w,h = (Decimal(str(slot[k])) for k in ("x","y","width","height"))
        assert w >= Decimal(str(d["minWidth"])) and h >= Decimal(str(d["minHeight"]))
        assert w*h/100 >= Decimal(str(d["minArea"]))
        right,bottom = left+w,top+h
        assert 0<=left<right<=100 and 0<=top<bottom<=100
        assert not any(min(right,r)>max(left,l) and min(bottom,b)>max(top,t)
                       for l,t,r,b in selected)
        selected.append((left,top,right,bottom))


def best(study, baseline, pins):
    available = [[baseline[d["id"]]] if d["id"] in pins else d["allowedSlots"]
                 for d in study["departments"]]
    alternatives = []
    for combo in product(*available):
        placements = dict(zip((d["id"] for d in study["departments"]),combo))
        validate(study,placements)
        alternatives.append((score(study,placements)[0],placements))
    return min(alternatives,key=lambda pair:pair[0])[1],len(alternatives)


def main():
    source = json.loads(ORIGINAL.read_text(encoding="utf-8"))
    study = deepcopy(source)
    study["slots"].append(FOOTPRINT)
    exam = next(d for d in study["departments"] if d["id"]=="exam")
    exam["allowedSlots"].append(FOOTPRINT["id"])
    assert all(a["trips"]==b["trips"] for a,b in zip(source["flows"],study["flows"]))
    baseline = {d["id"]:d["currentSlot"] for d in study["departments"]}
    validate(study,baseline)
    with_pins,pinned_count = best(study,baseline,{"exam"})
    suggestion,option_count = best(study,baseline,set())

    actions = [
        ("manual-east","Manual east","manual",[],{**baseline,"internal_wait":"wait_east"}),
        ("exam-pinned","Exam pinned","solver",["exam"],with_pins),
        ("centroid-optimum","Centroid optimum","solver",[],suggestion),
        ("south-clearance","South clearance","manual",["exam"],
         {**baseline,"internal_wait":"wait_northeast","exam":FOOTPRINT["id"]}),
    ]
    alternatives = []
    baseline_score,base_legs = score(study,baseline)
    expected = dict(name=study["name"],unit="trip·plan-units",baseline_score=str(baseline_score),
                    fixed_departments=sum(d["fixed"] for d in study["departments"]),
                    patient_trips=sum(row["trips"] for row in study["flows"]),
                    directed_pairs=len(study["flows"]),unrestricted_assignments=option_count,
                    exam_pinned_assignments=pinned_count,options={})
    for ident,name,kind,pins,placement in actions:
        validate(study,placement)
        overrides = {d:slot for d,slot in placement.items() if slot != baseline[d]}
        alternatives.append(dict(id=ident,name=name,assignments=overrides,pins=pins,source=kind,archived=False))
        total,legs = score(study,placement)
        reduction = baseline_score-total
        changes = sorted(((a,b,value-legs[(a,b)]) for (a,b),value in base_legs.items()),
                         key=lambda trip:abs(trip[2]),reverse=True)
        expected["options"][ident] = dict(name=name,score=str(total),reduction=str(reduction),
              reduction_percent=round(float(reduction*100/baseline_score),8),
              assignments=overrides,pins=pins,top_directed_leg_changes=[
                  {"from":a,"to":b,"reduction":str(delta)} for a,b,delta in changes[:5]
              ])
    write_json(OPTION_PROJECT,dict(version=1,study=study,alternatives=alternatives,activeId="south-clearance"))
    write_json(SCOREBOOK,expected)
    print(f"Baseline {baseline_score}")
    for option in expected["options"].values():
        print(f'{option["name"]}: {option["score"]} ({option["reduction_percent"]}%)')


if __name__ == "__main__":
    main()
