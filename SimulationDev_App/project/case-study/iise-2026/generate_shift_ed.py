"""Generate annual native LineSimulator ED models with finite chairs and shift staffing."""
import argparse
from functools import partial
import json
from math import floor
from pathlib import Path

from generate_native_ed import XY, create_ed
from run_app_screens import projected_rows, read_rows

HERE = Path(__file__).resolve().parent
OUT = HERE / "annual-shifts"
DOCTOR_WINDOWS = ("07:00-15:00", "15:00-23:00", "23:00-07:00")
NURSE_WINDOWS = ("07:00-19:00", "09:00-21:00", "11:00-23:00", "15:00-03:00")
DOCTORS = [(4,5,3), (4,5,3), (5,6,3), (5,6,3), (6,7,4)]
NURSES = [(1,1,1,1), (1,1,1,1), (1,1,1,2), (1,1,1,2), (1,1,2,2)]
BEDS = [14,14,15,15,16]
BASE_GENERAL_NURSES = 2
BASE_TRIAGE_NURSES = 2
ROOMS = 5
P1_TEAM = 2


def add_utilization_recordings(model):
    """Capture cumulative and clock-hour staff utilization when each patient leaves."""
    outcomes = next(e for e in model["simulation"]["elements"] if e["name"] == "Patient outcomes")
    for resource, label in (("Doctors by shift", "Doctors"), ("General nurses by shift", "General nurses")):
        outcomes["values"]["columns"] += (
            f'\nResourceUtilization("{resource}") | {label} utilization to date | % | 6'
            f'\nResourceUtilization("{resource}", 18) | {label} 18h utilization to date | % | 6'
        )


def add_completed_visit_recordings(model):
    """Exclude the synthetic arrival clock and overlapping care from patient waiting."""
    simulation = model["simulation"]
    declarations = ("EntryQueueClock", "ResultWaitStart", "EDQueueWait", "EDSystemWait")
    simulation["run"]["declarations"] += "".join(f"\nattribute {name} number" for name in declarations)
    elements = {e["name"]: e for e in simulation["elements"]}
    for mode in ("Walk-in", "Ambulance"):
        fields = elements[f"{mode} patient attributes"]["values"]
        fields["lines"] += "\nEntryQueueClock = WaitingTime\nResultWaitStart = 0"
    elements["Wait for lab and X-ray results"]["values"]["startTimeAttribute"] = "ResultWaitStart"
    finish = elements["Calculate first-doctor wait and LOS"]["values"]
    finish["lines"] += ("\nEDQueueWait = WaitingTime-EntryQueueClock"
                        "\nEDSystemWait = EDQueueWait + IF(ResultWaitStart > 0, MAX(0, LabReady-ResultWaitStart), 0)")
    outcomes = elements["Patient outcomes"]["values"]
    outcomes.update(hourlyArrival="Arrived", hourlyWait="EDSystemWait",
                    completedVisit="yes", visitFirstContact="DoctorFirst",
                    visitWaitDescription="Waiting includes resource queues after ED arrival and the remaining wait for diagnostic results. Travel, active care and time spent boarding in a bed are excluded.")
    outcomes["columns"] += "\nEntryQueueClock\nResultWaitStart\nEDQueueWait\nEDSystemWait"


def schedule(windows, levels):
    return "\n".join(f"{window} {value}" for window,value in zip(windows,levels))


def footprint_capacity(area, chair_module, person_area, reserve):
    if min(area, chair_module, person_area) <= 0 or reserve < 0:
        raise ValueError("Area factors must be positive and reserved people cannot be negative.")
    return max(0, min(floor(area/chair_module), floor(area/person_area)-reserve))


def insert_chairs(ed, key, pool, name, entry, queue, departure, position, lane):
    """Offer a chair once. A patient without a seat follows the same clinical queue."""
    entry_block = ed.elements[entry]
    assert entry_block["to"] == [queue]
    entry_block["to"] = [key+"offer"]
    assert ed.elements[queue]["to"] == [departure]
    ed.elements[queue]["to"] = [key+"exit"]
    ed.add(key+"offer", f"Offer {name} chair", "trySeize", dict(resource=pool),
           [key+"sat",key+"standing"], lane)
    ed.assign(key+"sat", f"{name.capitalize()} seating available",
              ["ChairSeated = 1"], key+"entry", lane)
    overflow = "extstandingpool" if pool=="extchairs" else "intstandingpool"
    ed.assign(key+"standing", f"{name.capitalize()} standing overflow",
              ["ChairSeated = 0"], key+"stand_tally", lane)
    ed.seize(key+"stand_tally", f"Count {name} standing overflow", overflow, key+"entry", lane)
    ed.collect(key+"entry", f"Enter {name} wait", ["Acuity", "ChairSeated"], queue, lane, position)
    ed.collect(key+"exit", f"Leave {name} wait", ["Acuity", "ChairSeated"], key+"release_check", lane)
    ed.decide(key+"release_check", f"{name.capitalize()} chair held?", "ChairSeated = 1",
              key+"release", key+"stand_leave", lane)
    ed.release(key+"release", f"Free {name} chair", pool, departure, lane)
    ed.release(key+"stand_leave", f"Stop counting {name} standing overflow", overflow, departure, lane)


def configure_staff_and_seats(ed, *, doctors, nurses, ext, internal):
    ed.parameters["scheduleClockStart"] = "00:00"
    ed.elements["doctor"]["values"] = {"count":0, "staffingSchedule":schedule(DOCTOR_WINDOWS, doctors)}
    ed.elements["doctor"]["name"] = "Doctors by shift"
    ed.elements["nurse"]["values"] = {"count":BASE_GENERAL_NURSES,
                                     "staffingSchedule":schedule(NURSE_WINDOWS, nurses)}
    ed.elements["nurse"]["name"] = "General nurses by shift"
    ed.resource("triagenurse", "Dedicated triage nurses, 24 hours", BASE_TRIAGE_NURSES)
    ed.elements["triage"]["values"]["resource"] = "triagenurse"
    ed.resource("extchairs", f"External waiting chairs ({ext})", ext)
    ed.resource("intchairs", f"Internal waiting chairs ({internal})", internal)
    ed.resource("extstandingpool", "External standing overflow count", 10000)
    ed.resource("intstandingpool", "Internal standing overflow count", 10000)
    ed.place("extchairs", "Occupied external chairs", "external_seat", "Buffer")
    ed.place("intchairs", "Occupied internal chairs", "internal_seat", "Buffer")
    ed.place("extstandingpool", "External standing overflow count", "external_stand", "Buffer")
    ed.place("intstandingpool", "Internal standing overflow count", "internal_stand", "Buffer")

    insert_chairs(ed, "ext", "extchairs", "external triage", "walkin", "triage_queue",
                  "triage_walk", "external", 12)
    insert_chairs(ed, "exam_wait", "intchairs", "internal first exam", "waiting", "exam_room",
                  "exam_walk", "waiting", 13)

    # Paths from either diagnostic route merge into the same post-exam waiting area.
    ed.elements["no_scan_walk"]["to"] = ["diag_waitoffer"]
    ed.elements["return_walk"]["to"] = ["diag_waitoffer"]
    # The diagnostic wait extends across result turnaround and doctor analysis. Release
    # the chair when a room is assigned to the patient for the diagnosis meeting.
    ed.add("diag_waitoffer", "Offer internal diagnostic chair", "trySeize", dict(resource="intchairs"),
           ["diag_waitsat","diag_waitstanding"], 14)
    ed.assign("diag_waitsat", "Diagnostic seat available", ["ChairSeated = 1"], "diag_waitentry", 14)
    ed.assign("diag_waitstanding", "Diagnostic standing overflow", ["ChairSeated = 0"], "diag_stand_tally", 14)
    ed.seize("diag_stand_tally", "Count internal diagnostic standing overflow", "intstandingpool",
             "diag_waitentry", 14)
    ed.collect("diag_waitentry", "Enter internal diagnostic wait", ["Acuity","ChairSeated"],
               "results", 14, "waiting")
    ed.elements["diagnosis_room"]["to"] = ["diag_waitexit"]
    ed.collect("diag_waitexit", "Leave internal diagnostic wait", ["Acuity","ChairSeated"],
               "diag_waitrelease_check", 14)
    ed.decide("diag_waitrelease_check", "Internal diagnostic chair held?", "ChairSeated = 1",
              "diag_waitrelease", "diag_stand_leave", 14)
    ed.release("diag_waitrelease", "Free internal diagnostic chair", "intchairs", "diagnosis_walk", 14)
    ed.release("diag_stand_leave", "Stop counting internal diagnostic standing overflow", "intstandingpool",
               "diagnosis_walk", 14)

    ed.elements["p3_admission"]["to"][0] = "p3_wait_walk"
    ed.travel("p3_wait_walk", "Diagnosis to internal bed waiting", 35, ["exam",(39,52),"waiting"],
              "p3_bed", 15)
    ed.elements["p3_bed"]["name"] = "Admitted P3 waits for ED bed"
    ed.items = [(key,label,XY["waiting"] if key == "p3_bed" else position,symbol)
                for key,label,position,symbol in ed.items]
    ed.elements["p3_bed_walk"]["name"] = "Internal waiting to ED bed"
    ed.paths = [(key, "Internal waiting to ED bed" if key=="p3_bed_walk" else label,
                 [(27,54),(43,49),(51,23),(60,14)] if key=="p3_bed_walk" else route)
                for key,label,route in ed.paths]
    insert_chairs(ed, "bed_wait", "intchairs", "internal admitted bed", "p3_wait_walk",
                  "p3_bed", "p3_bed_walk", "waiting", 15)


def build_cases(rows, area):
    for year in range(1,6):
        demand = projected_rows(rows,1.04**year)
        config = dict(doctors=DOCTORS[year-1],nurses=NURSES[year-1],
                      ext=9+year,internal=45+5*year)
        yield f"ed-shifts-year-{year}",year,demand,config,None
    demand = projected_rows(rows,1.04**5)
    stress = {**area, "external_net_sqft":100, "internal_net_sqft":255,
              "chair_module_sqft":20, "person_factor_sqft":15,
              "external_reserved_people":3, "internal_reserved_people":12}
    for name, inputs in [("footprint",area),("seating-stress",stress)]:
        ext = footprint_capacity(inputs["external_net_sqft"],inputs["chair_module_sqft"],
                                 inputs["person_factor_sqft"],inputs["external_reserved_people"])
        internal = footprint_capacity(inputs["internal_net_sqft"],inputs["chair_module_sqft"],
                                      inputs["person_factor_sqft"],inputs["internal_reserved_people"])
        if min(ext,internal) < 1:
            raise ValueError("Area sensitivity requires room for at least one chair in each configured room.")
        yield f"ed-shifts-year-5-{name}",5,demand,dict(doctors=DOCTORS[-1],nurses=NURSES[-1],
                                                       ext=ext,internal=internal),inputs


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("workbook",type=Path)
    parser.add_argument("--output",type=Path,default=OUT)
    parser.add_argument("--external-net-sqft",type=float,default=180)
    parser.add_argument("--internal-net-sqft",type=float,default=740)
    parser.add_argument("--chair-module-sqft",type=float,default=20)
    parser.add_argument("--person-factor-sqft",type=float,default=15)
    parser.add_argument("--external-reserved-people",type=int,default=3)
    parser.add_argument("--internal-reserved-people",type=int,default=12)
    args = parser.parse_args()
    area = {key:getattr(args,key) for key in
            ("external_net_sqft","internal_net_sqft","chair_module_sqft","person_factor_sqft",
             "external_reserved_people","internal_reserved_people")}
    rows = read_rows(args.workbook)
    output = args.output
    output.mkdir(parents=True,exist_ok=True)
    manifest = {}
    for name,year,arrivals,config,footprint in build_cases(rows,area):
        configure = partial(configure_staff_and_seats,**config)
        native = create_ed(arrivals,name,doctors=max(config["doctors"]),nurses=BASE_GENERAL_NURSES,
                           rooms=ROOMS,beds=BEDS[year-1],triage=BASE_TRIAGE_NURSES,p1_team=P1_TEAM,
                           hours=28*24*2+7*24,repeats=1,replay_cycles=2,p2_donor_rows=rows,
                           configure=configure, clinical_objects=name == "ed-shifts-year-5")
        if name == "ed-shifts-year-5":
            add_utilization_recordings(native)
            add_completed_visit_recordings(native)
        model = output/f"{name}.model"
        model.write_text(json.dumps(native,indent=2)+"\n",encoding="utf-8")
        manifest[model.name] = {
            "year":year,"cohort_arrivals":len(arrivals),"clinical_cohort_days":28,
            "simulation_clock_start":"00:00","burn_in_days":28,"drain_days_no_arrivals":7,
            "doctor_shift_windows":DOCTOR_WINDOWS,"doctor_posts":config["doctors"],
            "nurse_shift_windows":NURSE_WINDOWS,"general_nurse_shift_additions":config["nurses"],
            "general_nurses_24h_base":BASE_GENERAL_NURSES,"dedicated_triage_nurses":BASE_TRIAGE_NURSES,
            "p1_doctor_team":P1_TEAM,"exam_rooms":ROOMS,"ed_beds":BEDS[year-1],
            "external_chairs":config["ext"],"internal_chairs":config["internal"],"footprint":footprint,
        }
        print(model.name,len(arrivals),config["ext"],config["internal"],flush=True)
    (output/"annual-shift-inputs.json").write_text(json.dumps(manifest,indent=2)+"\n",encoding="utf-8")


if __name__ == "__main__":
    main()
