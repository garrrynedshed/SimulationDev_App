"""Summarize the IISE workbook and project arrivals over five years."""

import argparse
from collections import Counter
from datetime import datetime
from hashlib import sha256
import json
from pathlib import Path
from statistics import mean

from openpyxl import load_workbook


def audit(path):
    workbook = load_workbook(path, read_only=True, data_only=True)
    try:
        rows = list(workbook["simulated_arrivals"].values)
    finally:
        workbook.close()

    headers, *records = rows
    expected_headers = (
        "ID", "arrival_time", "priority", "hospitalization_time_hours",
        "arrival_by_ambulance", "bed_needed", "blood_work_needed", "xray_needed",
    )
    if headers != expected_headers:
        raise ValueError(f"Unexpected workbook columns: {headers}")

    if any(
        not isinstance(arrival, datetime) or priority not in {"P1", "P2", "P3", "P4", "P5"}
        or not isinstance(hours, (int, float)) or hours < 0
        or any(type(flag) is not bool for flag in flags)
        for _, arrival, priority, hours, *flags in records
    ):
        raise ValueError("Unexpected arrival, priority, duration, or flag")

    timestamps = [record[1] for record in records]
    days = (max(timestamps).date() - min(timestamps).date()).days + 1
    by_priority = {}
    for priority in ("P1", "P2", "P3", "P4", "P5"):
        group = [record for record in records if record[2] == priority]
        by_priority[priority] = {
            "arrivals": len(group),
            "ambulance": sum(record[4] for record in group),
            "bed_flag": sum(record[5] for record in group),
            "blood_flag": sum(record[6] for record in group),
            "xray_flag": sum(record[7] for record in group),
            "mean_hospitalization_input_hours": mean(record[3] for record in group),
        }

    return {
        "workbook": path.name,
        "workbook_sha256": sha256(path.read_bytes()).hexdigest(),
        "rows": len(records),
        "unique_ids": len({record[0] for record in records}),
        "first_arrival": min(timestamps).isoformat(),
        "last_arrival": max(timestamps).isoformat(),
        "calendar_days": days,
        "by_priority": by_priority,
        "bed_flag_duration_disagreements": sum(record[5] != (record[3] > 0) for record in records),
        "arrivals_by_hour_of_day": dict(sorted(Counter(t.hour for t in timestamps).items())),
        "projected_daily_arrivals": {year: len(records) / days * 1.04**year for year in range(6)},
    }


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("workbook", type=Path)
    args = parser.parse_args()
    print(json.dumps(audit(args.workbook), indent=2))
