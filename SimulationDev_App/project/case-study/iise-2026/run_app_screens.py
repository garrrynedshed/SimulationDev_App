"""Replay the IISE event pattern through the published LineSimulator worker.

Run: python run_app_screens.py simulated_arrivals.xlsx [path/to/LineSimulator.Worker.exe]
Requires openpyxl. Writes the editable models and summarized evidence beside this script.
"""
from collections import Counter
from datetime import timedelta
import csv
import json
import math
import os
from pathlib import Path
import random
from statistics import mean
import subprocess
import sys
from tempfile import TemporaryDirectory

from openpyxl import load_workbook


PERIOD_SECONDS = 28 * 24 * 3600
REPEATS = 30
GROWTH = 1.04 ** 5
HERE = Path(__file__).resolve().parent


def read_rows(path):
    with path.open("rb") as file:
        workbook = load_workbook(file, read_only=True, data_only=True)
        try:
            header, *values = workbook["simulated_arrivals"].values
        finally:
            workbook.close()
    assert header == ("ID", "arrival_time", "priority", "hospitalization_time_hours",
                      "arrival_by_ambulance", "bed_needed", "blood_work_needed", "xray_needed")
    return values


def projected_rows(rows, growth=GROWTH):
    rng = random.Random(2026)
    added = round(len(rows) * (growth - 1))
    sampled = rng.choices(rows, k=added)
    # Preserve the sampled day and hour while avoiding exact cloned arrival times.
    return sorted([*rows, *((row[0], row[1].replace(minute=0, second=0)
                            + timedelta(seconds=rng.randrange(3600)), *row[2:]) for row in sampled)],
                  key=lambda row: row[1])


def indexed(values, name="ReplayIndex", first=1):
    """Build a balanced IF tree so long arrival files do not create deep recursion."""
    if len(values) == 1:
        return str(values[0])
    middle = len(values) // 2
    return (f"IF({name}<{first+middle},{indexed(values[:middle], name, first)},"
            f"{indexed(values[middle:], name, first+middle)})")


def model(rows, origin, kind, capacity, stem, all_flagged=False):
    if kind == "triage":
        relevant = [row for row in rows if not row[4]]
    else:
        relevant = [row for row in rows if row[2] in ("P1", "P2")
                    or (row[2] == "P3" and row[5]) or (all_flagged and row[5])]
    seen = -1
    ticks = []
    for row in relevant:
        tick = round((row[1] - origin).total_seconds() * 1_000_000)
        seen = max(tick, seen + 1, 1)
        ticks.append(seen)
    gaps = [PERIOD_SECONDS + (ticks[0] - ticks[-1])/1e6]
    gaps.extend((after - before)/1e6 for before, after in zip(ticks, ticks[1:]))
    replay = f"IF(ReplaySerial=1,{ticks[0]/1e6},{indexed(gaps)})"

    attributes = ("ReplaySerial", "ReplayIndex", "Arrived", "Priority", "Service", "Wait")
    declarations = ["variable ReplayCount number = 0",
                    *(f"attribute {name} number" for name in attributes)]
    assignments = [
        "Arrived = TimeNow",
        "Priority = " + indexed([row[2][1:] for row in relevant]),
    ]
    if kind == "triage":
        assignments.append("Service = UNIFORM(300,900)")
        label, queue = "Triage nurses", "Walk-in triage"
    else:
        holds = indexed([row[3] for row in relevant])
        # Cover missing P2 stays with draws from positive, bed-flagged P2 observations.
        p2_durations = [row[3] for row in rows if row[2] == "P2" and row[5] and row[3] > 0]
        p2_resample = indexed(p2_durations, "DonorIndex")
        declarations.extend(["attribute Stay number", "attribute InitialTreatment number",
                             "attribute DonorIndex number"])
        assignments.extend([
            "DonorIndex = 1+MIN(" + str(len(p2_durations)-1)
            + ",ROUNDUP(UNIFORM(0," + str(len(p2_durations)) + "),0)-1)",
            f"Stay = {holds}",
            f"Stay = IF(Stay<=0,{p2_resample},Stay)",
            "InitialTreatment = IF(Priority=1,TRIANGULAR(0,0,3600),"
            "IF(Priority=2,MAX(1,NORMAL(1800,600)),0))",
            "Service = IF(Priority=1 AND UNIFORM(0,1)<0.05,MAX(1,InitialTreatment),"
            "IF(Stay<24,MAX(1,InitialTreatment,Stay*3600),"
            "InitialTreatment+TRIANGULAR(1800,5400,14400)))",
        ])
        label, queue = "Staffed ED beds", "ED bed occupancy"
    time = lambda value: {"value": value, "unit": "s"}

    def block(i, typ, name, values, to, **extra):
        return dict(id=f"e{i}", type=typ, name=name, x=30 + (i-1)*182, y=100,
                    values=values, to=[f"e{x}" for x in to], **extra)

    def record(i, name, suffix, columns, to):
        return block(i, "collection", name,
                     dict(csvFile=f"{stem}-{suffix}.csv", columns=columns,
                          csvRepeats="all", csvStyle="standard"), [to])

    elements = [
        block(1, "create", "Replay event supply", dict(arrivals="always", interval=time(None)), [2]),
        block(2, "assign", "Advance replay row", dict(lines="ReplayCount = ReplayCount+1\n"
              f"ReplaySerial = ReplayCount\nReplayIndex = 1+MOD(ReplaySerial-1,{len(relevant)})"), [3]),
        block(3, "station", "Wait until scheduled arrival",
              dict(cycle=time(replay), cycleVaries="formula", breakdownEvery=time(None),
                   repair=time(None), changeoverEvery=None, changeover=time(None), changeoverVaries="same"),
              [4], breakdowns=False, changeovers=False),
        block(4, "assign", "Record arrival and service draw", dict(lines="\n".join(assignments)), [5]),
        record(5, "Queue arrivals", "arrivals", "Priority", 6),
        block(6, "process", queue, dict(resource="e10", work=time("Service"), workVaries="formula"), [7]),
        block(7, "assign", "Calculate queue wait", dict(lines="Wait = MAX(0,TimeNow-Arrived-Service)"), [8]),
        record(8, "Completed service", "completed", "Arrived\nPriority\nService\nWait", 9),
        block(9, "dispose", "Leave this screen", dict(countAs="output"), []),
        block(10, "resource", label, dict(count=capacity), []),
    ]
    elements[-1].update(x=elements[5]["x"], y=280)
    return dict(format="line-simulator-model", version=1, simulation=dict(
        run=dict(declarations="\n".join(declarations), hours=672, warmup=672, repeats=REPEATS, seed=2026),
        elements=elements)), len(relevant)


def percentile(values, probability):
    return sorted(values)[max(0, math.ceil(len(values)*probability)-1)]


def calculate_metrics(folder):
    starts = {}
    waits = []
    early_service = 0
    with Path(folder, "e8-1.rows").open(newline="", encoding="utf-8") as stream:
        assert next(csv.reader(stream)) == ["Repeat", "Time (s)", "Part", "Arrived", "Priority",
                                           "Service", "Wait"]
    for complete in sorted(Path(folder).glob("e8-*.rows")):
        with complete.open(newline="", encoding="utf-8") as stream:
            for row in csv.reader(stream):
                if row[0] == "Repeat":
                    continue
                arrived, wait = float(row[3]), float(row[6])
                if arrived <= PERIOD_SECONDS:
                    early_service += 1
                    continue
                starts[(int(row[0]), int(row[2]))] = arrived + wait
                waits.append(wait / 60)
    arrivals, censored = 0, Counter()
    served_by_priority, delayed_by_priority = Counter(), Counter()
    for arrival in Path(folder).glob("e5-*.rows"):
        with arrival.open(newline="", encoding="utf-8") as stream:
            for row in csv.reader(stream):
                if row[0] == "Repeat":
                    continue
                arrivals += 1
                priority = f"P{row[3]}"
                joined = float(row[1])
                start = starts.get((int(row[0]), int(row[2])))
                if start is None:
                    censored[priority] += 1
                else:
                    served_by_priority[priority] += 1
                    if start - joined > 1:
                        delayed_by_priority[priority] += 1
    return dict(arrivals=arrivals, completed_measured_arrivals=len(waits),
                arrivals_without_observed_completion=dict(censored),
                mean_completed_wait_min=mean(waits), p95_completed_wait_min=percentile(waits,.95),
                completed_wait_over_10_min=sum(wait > 10 for wait in waits)/len(waits),
                completed_by_priority=dict(served_by_priority),
                completed_wait_over_1_sec_by_priority=dict(delayed_by_priority),
                completions_from_warmup_arrivals=early_service)


def execute(path, executable):
    with TemporaryDirectory(prefix="iise-linesim-") as temp:
        env = dict(os.environ, LINESIM_CSV_STAGING=temp, LINESIM_CSV_DIRECTORY=str(HERE))
        with subprocess.Popen([str(executable)], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                              stderr=subprocess.PIPE, text=True, encoding="utf-8", env=env,
                              creationflags=subprocess.CREATE_NO_WINDOW) as worker:
            worker.stdin.write(json.dumps(path.read_text(encoding="utf-8"))+"\n")
            worker.stdin.flush()
            messages = [json.loads(line) for line in worker.stdout]
            error = worker.stderr.read()
            worker.wait()
        assert worker.returncode == 0 and messages[-1]["Result"], (error, messages[-1].get("Problem"))
        result = messages[-1]["Result"]
        assert not result["CsvErrors"], result["CsvErrors"]
        assert result["PartsIn"] == result["PartsOut"] + result["PartsInside"]
        result.pop("AnimationTrace")
        return calculate_metrics(temp), result


def main():
    default_worker = HERE.parents[2] / "app" / "LineSimulator.Worker.exe"
    workbook = Path(sys.argv[1])
    executable = Path(sys.argv[2]).resolve() if len(sys.argv) > 2 else default_worker
    current = read_rows(workbook)
    future = projected_rows(current)
    origin = current[0][1]
    runs = []
    for kind, horizon, capacity, flags in [
        ("triage","current",1,False), ("triage","current",2,False),
        ("triage","year-5",1,False), ("triage","year-5",2,False),
        ("beds","current",8,False), ("beds","year-5",8,False), ("beds","year-5",10,False),
        ("beds","year-5",12,False), ("beds","year-5",10,True), ("beds","year-5",12,True),
    ]:
        stem = f"{kind}-{horizon}-{capacity}" + ("-with-p4-p5-flags" if flags else "")
        path = HERE / f"{stem}.model"
        spec, arrivals = model(current if horizon == "current" else future, origin,
                               kind, capacity, stem, all_flagged=flags)
        path.write_text(json.dumps(spec, indent=2)+"\n", encoding="utf-8")
        metrics, result = execute(path, executable)
        assert metrics["arrivals"] == arrivals * REPEATS, (stem, metrics["arrivals"], arrivals)
        runs.append(dict(model=path.name, capacity=capacity, arrivals_per_replay=arrivals,
                         metrics=metrics, worker_result=result))
        print(stem, metrics, flush=True)
    evidence = dict(source=workbook.name, current_records=len(current), year_5_records=len(future),
                    growth_factor=GROWTH, repeats=REPEATS, epoch=origin.isoformat(),
                    caveats=[
                        "Arrival timestamps are replayed in their observed sequence. The year-five pattern adds in-hour arrivals by seeded resampling.",
                        "All runs start with 28 warm-up days then measure another repetition of the 28-day pattern.",
                        "Replications vary service durations and selected bed stays, and share the same fixed arrival trace.",
                        "Bed requests enter at ED arrival as a capacity stress screen. The model does not simulate clinical priority, deterioration, joint resources, or route timing.",
                        "The clinical-rules bed screen sends all P1/P2 and flagged P3 patients to a bed. Sensitivity also includes flagged P4/P5.",
                        "Bed wait statistics are for arrivals whose simulated bed occupancy ended before the measurement close. Counts of other arrivals are shown.",
                        "Arrival generator activity is plumbing. Ignore the app's automatic bottleneck ranking of the replay element.",
                    ], runs=runs)
    (HERE/"app-screen-results.json").write_text(json.dumps(evidence, indent=2)+"\n", encoding="utf-8")


if __name__ == "__main__":
    main()
