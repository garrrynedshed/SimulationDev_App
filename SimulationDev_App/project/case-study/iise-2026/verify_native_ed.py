"""Run the native ED models through the built desktop worker and verify flow."""
import argparse
from collections import Counter, defaultdict
import csv
from hashlib import sha256
import json
import math
import os
from pathlib import Path
from statistics import mean
import subprocess
from tempfile import TemporaryDirectory

HERE = Path(__file__).resolve().parent


def execute(model, worker, output):
    with TemporaryDirectory(prefix="iise-native-ed-") as segments:
        env = dict(os.environ, LINESIM_CSV_STAGING=segments, LINESIM_CSV_DIRECTORY=str(output))
        with subprocess.Popen([str(worker)], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                              stderr=subprocess.PIPE, text=True, encoding="utf-8", env=env,
                              creationflags=subprocess.CREATE_NO_WINDOW) as proc:
            proc.stdin.write(json.dumps(model.read_text(encoding="utf-8"))+"\n")
            proc.stdin.flush()
            messages = [json.loads(line) for line in proc.stdout]
            errors = proc.stderr.read()
            code = proc.wait()
        result = messages[-1]["Result"] if messages else None
        if code or result is None:
            raise RuntimeError((model.name, code, errors, messages[-1:] if messages else ""))
        if result["CsvErrors"]:
            raise RuntimeError(result["CsvErrors"])
        model_doc = json.loads(model.read_text(encoding="utf-8"))
        logs = {}
        for element in model_doc["simulation"]["elements"]:
            if element["type"] != "collection":
                continue
            filename = element["values"]["csvFile"]
            path = output / filename
            with path.open("w", newline="", encoding="utf-8") as text:
                for segment in sorted(Path(segments).glob(f'{element["id"]}-*.rows')):
                    with segment.open(newline="", encoding="utf-8-sig") as source:
                        text.writelines(source)
            with path.open(newline="", encoding="utf-8-sig") as text:
                logs[filename.removesuffix(".csv").rsplit("-",1)[-1]] = list(csv.DictReader(text))
        return model_doc, result, logs


def num(row, key):
    return float(row[key]) if row[key] else None


def verify_playback(frames, movements, outcomes):
    starts = [m for m in movements if m["Kind"] == 4]
    travel = [m for m in movements if m["TransitEndMicroseconds"] is not None]
    urgent = {int(num(row,"Acuity")): row for row in outcomes if num(row,"Acuity") <= 2}
    p2 = urgent[2]
    p2_id = int(p2["Part"])
    p2_start = round(num(p2,"DoctorFirst")*1e6)
    p1_start = round(num(urgent[1],"DoctorFirst")*1e6)
    first = next(m for m in starts if m["EntityId"] == p2_id and m["Microseconds"] == p2_start)
    resumed = [m for m in starts if m["EntityId"] == p2_id and m["Key"] == first["Key"]
               and m["Microseconds"] > p2_start]
    assert resumed and p2_start < p1_start < resumed[0]["Microseconds"]
    assert any(m["EntityId"] == p2_id and m["Key"] == first["Key"] and m["Kind"] == 2
               and m["Microseconds"] == p1_start for m in movements)

    donor = next(row for row in outcomes if num(row,"BloodStart") is not None)
    donor_id = int(donor["Part"])
    draw_start = round(num(donor,"BloodStart")*1e6)
    nurse = next(m["RelatedKey"] for m in starts if m["EntityId"] == donor_id
                 and m["Microseconds"] == draw_start)
    evidence = []
    for row in outcomes:
        if num(row,"EscortStart") is None:
            continue
        patient = int(row["Part"])
        start = round(num(row,"EscortStart")*1e6)
        end = round(num(row,"EscortEnd")*1e6)
        assert any(m["EntityId"] == patient and m["Microseconds"] == start
                   and m["TransitEndMicroseconds"] == end for m in travel)
        busy = [n["Busy"] for frame in frames if start <= frame["Microseconds"] < end
                for n in frame["Nodes"] if n["Key"] == nurse]
        assert busy and min(busy) >= 1
        evidence.append({
            "part": patient, "escort_start_seconds": start/1e6, "escort_end_seconds": end/1e6,
            "minimum_shared_nurses_busy_during_escort": min(busy),
            "scanner_queue_seconds": num(row,"ScanStart") - end/1e6,
        })
    return {
        "p2_first_start_seconds": p2_start/1e6,
        "p1_preemption_seconds": p1_start/1e6,
        "p2_resume_seconds": resumed[0]["Microseconds"]/1e6,
        "shared_nurse_trace_key": nurse,
        "escorts": evidence,
    }


def summarize(model_doc, result, logs):
    assert model_doc["simulation"]["run"]["repeats"] == 1
    expected = {e["id"] for e in model_doc["simulation"]["elements"] if e["type"] == "travel"}
    layout = model_doc["animation"]["workspace2d"]
    bound = {p["TravelId"] for p in layout["Paths"]}
    assert expected == bound and len(bound) == len(layout["Paths"])
    assert all(p["Points"][0] != p["Points"][-1] for p in layout["Paths"])
    assert result["PartsIn"] == result["PartsOut"] + result["PartsInside"]
    arrivals = [*logs["Walkarrival"], *logs["Ambarrival"]]
    arrived = {int(row["Part"]): row for row in arrivals}
    outcomes = logs["outcomes"]
    assert len(arrived) == len(arrivals)
    assert set(int(r["Part"]) for r in outcomes) <= arrived.keys()
    assert all(num(r,"Ambulance")==0 for r in logs["Walkarrival"])
    assert all(num(r,"Ambulance")==1 for r in logs["Ambarrival"])
    triage, internal_wait, attendance = logs["triage_log"], logs["waiting"], logs["attended"]
    triaged_ids = {int(row["Part"]) for row in triage}
    assert triaged_ids <= {int(row["Part"]) for row in logs["Walkarrival"]}
    assert {int(row["Part"]) for row in outcomes if num(row,"Ambulance")==0} <= triaged_ids
    assert all(num(row,"Acuity") >= 3 for row in internal_wait)
    scans, escorts, blood_work, review = [], [], [], []
    counts = Counter()
    by_priority = defaultdict(list)
    for row in outcomes:
        source = arrived[int(row["Part"])]
        priority = int(num(row,"Acuity"))
        assert priority == num(source,"Acuity") and num(row,"Ambulance") == num(source,"Ambulance")
        assert abs(num(row,"Arrived")-num(source,"Time (s)")) < 1e-5
        assert num(row,"DoctorWait") >= 0 and num(row,"LOS") >= num(row,"DoctorWait")
        assert num(row,"Discharged")+num(row,"ExternalTransfer")+num(row,"WardTransfer") == 1
        if priority <= 2:
            assert num(row,"UrgentReady") <= num(row,"DoctorFirst")
            assert not num(row,"ScanStart") and not num(row,"BloodStart")
        else:
            analysis = num(row,"AnalysisStart")
            assert analysis + 1e-6 >= num(row,"LabReady")
            if num(source,"XrayFlag"):
                start, end = num(row,"EscortStart"), num(row,"EscortEnd")
                assert math.isclose(end-start,70,abs_tol=1e-5)
                assert end <= num(row,"ScanStart") < num(row,"ScanEnd") <= analysis
                scans.append((num(row,"ScanStart"),num(row,"ScanEnd")))
                escorts.append((start,end))
            else:
                assert num(row,"ScanStart") is None and num(row,"EscortStart") is None
            if num(source,"BloodFlag"):
                draw_start, draw_end = num(row,"BloodStart"), num(row,"BloodEnd")
                assert 240-1e-5 <= draw_end-draw_start <= 480+1e-5
                assert 3600-1e-5 <= num(row,"LabReady")-draw_end <= 10800+1e-5
                if num(source,"XrayFlag"):
                    assert draw_end <= num(row,"EscortStart")
                    counts["both_tests_in_order"] += 1
                else:
                    counts["blood_only_waited_for_lab"] += 1
                blood_work.append((draw_start,draw_end))
            review.append(analysis)
        counts["nursing_rounds"] += int(num(row,"NursingRounds"))
        counts["repeat_stabilizations"] += int(num(row,"Deteriorations"))
        counts["home"] += int(num(row,"Discharged"))
        counts["external_transfer"] += int(num(row,"ExternalTransfer"))
        counts["internal_transfer"] += int(num(row,"WardTransfer"))
        by_priority[priority].append(row)
    scans.sort()
    assert all(a[1] <= b[0]+1e-5 for a,b in zip(scans,scans[1:]))
    counts.update(dict(scans=len(scans), escort_trips=len(escorts), blood_draws=len(blood_work),
                       results_reviews=len(review)))
    arrival_counts = Counter(int(num(row,"Acuity")) for row in arrivals)
    first_counts = defaultdict(list)
    for row in attendance:
        first_counts[int(num(row,"Acuity"))].append(row)
    trace = result["AnimationTrace"]
    frames = trace["Frames"]
    movements = [m for frame in frames for m in frame["Movements"]]
    travel_moves = [m for m in movements if m["TransitEndMicroseconds"] is not None]
    duration_by_key = {m["Key"]: (m["TransitEndMicroseconds"]-m["Microseconds"])/1e6 for m in travel_moves}
    outlook = {}
    for priority, count in sorted(arrival_counts.items()):
        visited = by_priority[priority]
        seen = first_counts[priority]
        wait_cutoff = {2:1800,3:3600,4:21600}.get(priority)
        outlook[f"P{priority}"] = {
            "arrivals": count,
            "first_doctor_passed_before_cutoff": len(seen),
            "complete_visits": len(visited),
            "mean_door_to_doctor_minutes": mean(num(r,"DoctorWait")/60 for r in seen) if seen else None,
            "mean_los_hours": mean(num(r,"LOS")/3600 for r in visited) if visited else None,
            "arrivals_in_target": sum(num(r,"DoctorWait") <= wait_cutoff for r in seen) if wait_cutoff else None,
            "all_arrivals_target_denominator": count,
            "p1_ready_no_bed_or_doctor_delay": sum(num(r,"DoctorFirst") == num(r,"UrgentReady") for r in seen)
                                                if priority==1 else None,
        }
    summary = {
        "arrivals": len(arrivals),
        "outcomes": len(outcomes),
        "triage_completed": len(triage),
        "arrival_source_counts": {"walk_in": len(logs["Walkarrival"]), "ambulance": len(logs["Ambarrival"])},
        "timed_travel_bindings": len(bound), "rules_verified_on_completed_visits": dict(counts),
        "per_acuity_single_run": outlook, "trace": {
            "frames": len(frames), "truncated": trace["Truncated"],
            "playback_end_seconds": trace["PlaybackEndMicroseconds"]/1e6,
            "travel_entry_events": len(travel_moves), "distinct_travel_keys": len(duration_by_key),
            "source_keys_on_travel": sorted({m["CreateKey"] for m in travel_moves}),
            "duration_seconds_by_travel_key": duration_by_key,
        },
    }
    if len(arrivals) == 6:
        assert not trace["Truncated"] and len(outcomes) == 6
        summary["playback_flow_checks"] = verify_playback(frames, movements, outcomes)
    return summary


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("worker", type=Path, help="Path to the staged LineSimulator.Worker.exe")
    parser.add_argument("models", nargs="*", type=Path)
    parser.add_argument("--keep-csv", type=Path, help="Optional destination for patient detail logs")
    args = parser.parse_args()
    models = args.models or [HERE/f"{name}.model" for name in
                          ("ed-native-current-all-doctor-p1","ed-native-year-5","ed-native-playback")]
    worker = args.worker.resolve()
    evidence = {"worker_sha256": sha256(worker.read_bytes()).hexdigest(), "runs": {}}
    with TemporaryDirectory(prefix="iise-native-output-") as temp:
        output = args.keep_csv.resolve() if args.keep_csv else Path(temp)
        output.mkdir(parents=True, exist_ok=True)
        for model in models:
            doc, result, logs = execute(model, worker, output)
            summary = summarize(doc, result, logs)
            print(model.name, summary, flush=True)
            evidence["runs"][model.name] = {
                "model_sha256": sha256(model.read_bytes()).hexdigest(), **summary,
            }
    if not args.models:
        (HERE/"native-ed-verification.json").write_text(json.dumps(evidence,indent=2)+"\n",encoding="utf-8")


if __name__ == "__main__":
    main()
