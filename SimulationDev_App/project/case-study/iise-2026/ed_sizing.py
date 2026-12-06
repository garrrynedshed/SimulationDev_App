"""Independent ED sizing model. Run: python ed_sizing.py INPUT.xlsx OUTPUT.json."""

from collections import defaultdict
from dataclasses import asdict, dataclass
from heapq import heappop, heappush
from itertools import count
from math import ceil, floor, sqrt
from random import Random
from statistics import mean, stdev
from sys import argv
import json

from openpyxl import load_workbook


@dataclass(frozen=True)
class Patient:
    priority: int
    hours: float
    ambulance: bool
    bed: bool
    blood: bool
    xray: bool


def read_arrivals(path):
    sheet = load_workbook(path, read_only=True, data_only=True).active
    dates = defaultdict(list)
    rows = iter(sheet.values)
    expected = ('ID', 'arrival_time', 'priority', 'hospitalization_time_hours',
                'arrival_by_ambulance', 'bed_needed', 'blood_work_needed', 'xray_needed')
    assert next(rows) == expected
    for _, when, priority, hours, *flags in rows:
        dates[when.date()].append((when.hour * 60 + when.minute,
                                   Patient(int(priority[-1]), hours, *flags)))
    weekdays = defaultdict(list)
    for date, day in sorted(dates.items()):
        weekdays[date.weekday()].append(day)
    return weekdays


@dataclass(frozen=True)
class Config:
    doctors: int
    nurses: int
    rooms: int
    beds: int
    file_flags: bool = False
    retain_lab_room: bool = False
    front_door_screen: bool = False
    p1_team_size: int = 0
    triage_rooms: int = 1
    impute_p2_stay: bool = True


class Resource:
    """Non-preemptive resource, FIFO within the supplied priority."""

    def __init__(self, sim, capacity):
        self.sim = sim
        self.capacity = capacity
        self.usages = 0
        self.queue = []

    def request(self, priority, continuation):
        heappush(self.queue, (priority, next(self.sim.order), continuation))
        self.dispatch()

    def release(self):
        self.usages -= 1
        assert self.usages >= 0
        self.dispatch()

    def dispatch(self):
        while self.queue and self.usages < self.capacity:
            _, _, continuation = heappop(self.queue)
            self.usages += 1
            self.sim.post(0, continuation)


class Doctors:
    """P1 occupies a team and suspends lower-acuity tasks when necessary."""

    def __init__(self, sim, capacity, team):
        self.sim = sim
        self.capacity = capacity
        self.team = team or capacity
        self.queue = []
        self.active = {}

    def request(self, priority, length, start, finish):
        heappush(self.queue, (priority, next(self.sim.order), length, start, finish))
        self.dispatch()

    def dispatch(self):
        while self.queue:
            next_priority = self.queue[0][0]
            needed = self.team if next_priority == 1 else 1
            active_slots = sum(self.team if record[0] == 1 else 1
                               for _, record in self.active.values())
            if next_priority == 1 and self.capacity - active_slots < needed:
                candidates = sorted(((token, ends, record)
                                     for token, (ends, record) in self.active.items()
                                     if record[0] != 1),
                                    key=lambda item: item[2][:2], reverse=True)
                to_suspend = needed - (self.capacity - active_slots)
                if len(candidates) < to_suspend:
                    break
                for token, ends, record in candidates[:to_suspend]:
                    priority, job, _, _, finish = record
                    del self.active[token]
                    heappush(self.queue, (priority, job, ends - self.sim.now, None, finish))
                active_slots -= to_suspend
            if self.capacity - active_slots < needed:
                break
            self.start(heappop(self.queue))

    def start(self, record):
        _, _, length, start, finish = record
        token = next(self.sim.order)
        self.active[token] = (self.sim.now + length, record)
        if start:
            start()

        def complete():
            if token not in self.active:
                return
            del self.active[token]
            finish()
            self.dispatch()

        self.sim.post(length, complete)


class EmergencyDepartment:
    def __init__(self, config, end, warmup, p2_stays):
        self.config = config
        self.now = 0
        self.end = end
        self.warmup = warmup
        self.p2_stays = p2_stays
        self.order = count()
        self.events = []
        self.doctors = Doctors(self, config.doctors, config.p1_team_size)
        self.nurses = Resource(self, config.nurses)
        self.triage = Resource(self, config.triage_rooms)
        self.rooms = Resource(self, config.rooms)
        self.beds = Resource(self, config.beds)
        self.xray = Resource(self, 1)
        self.chairs = 0
        self.wait = defaultdict(list)
        self.stay = defaultdict(list)
        self.p1_ready_wait = []
        self.p1_bed_wait = []
        self.p1_doctor_wait = []
        self.daily_chair_max = defaultdict(int)
        self.daily_bed_max = defaultdict(int)

    def post(self, delay, continuation):
        heappush(self.events, (self.now + max(0, delay), next(self.order), continuation))

    def after_grant(self, resource, priority):
        return lambda continuation: resource.request(priority, continuation)

    def after(self, duration):
        return lambda continuation: self.post(duration, continuation)

    def doctor(self, priority, duration, start=None):
        return lambda continuation: self.doctors.request(priority, duration, start, continuation)

    def start_patient(self, patient, rng):
        routine = self.patient_path(patient, rng)

        def advance():
            try:
                next(routine)(advance)
            except StopIteration:
                return

        advance()

    def run(self):
        while self.events:
            self.now, _, event = heappop(self.events)
            event()

    def change_chairs(self, amount):
        self.chairs += amount
        assert self.chairs >= 0
        if self.warmup <= self.now < self.end:
            day = floor(self.now / 1440)
            self.daily_chair_max[day] = max(self.daily_chair_max[day], self.chairs)

    def track_beds(self):
        if self.warmup <= self.now < self.end:
            day = floor(self.now / 1440)
            self.daily_bed_max[day] = max(self.daily_bed_max[day], self.beds.usages)

    def record_carryover(self):
        self.change_chairs(0)
        self.track_beds()

    def check_nurse(self, priority, hours, rng, state):
        """Start hourly nursing checks while the bed remains occupied."""
        for delay, duration in ((60 * i, rng.uniform(5, 15))
                                for i in range(1, ceil(hours / 60))):
            def request(duration=duration):
                if not state[0]:
                    return

                def care():
                    if state[0]:
                        self.post(duration, self.nurses.release)
                    else:
                        self.nurses.release()

                self.nurses.request(priority, care)

            self.post(delay, request)

    def patient_path(self, patient, rng):
        arrival = self.now
        measure = self.warmup <= arrival < self.end
        p = patient.priority
        # Draw visit-specific values up front so scenario changes preserve random draws.
        triage_time = rng.uniform(5, 15)
        exam = rng.triangular(10, 20, 15)
        blood = rng.uniform(4, 8)
        lab = rng.uniform(60, 180)
        xray = max(0.01, rng.gauss(10, 2))
        analysis = rng.uniform(10, 15)
        diagnosis = max(0.01, rng.gauss(13, sqrt(5)))
        urgent = 60 * rng.betavariate(2, 4) if p == 1 else max(0.01, rng.gauss(30, 10))
        transfer = rng.random() < 0.05
        ward_delay = rng.triangular(30, 240, 90)
        care_rng = Random(rng.getrandbits(64))
        deterioration_rng = Random(rng.getrandbits(64))
        imputed_hours = rng.choice(self.p2_stays)
        hours = imputed_hours if p == 2 and patient.hours == 0 and self.config.impute_p2_stay else patient.hours
        boarding = hours * 60 if hours < 24 else ward_delay
        admitted = patient.bed if self.config.file_flags else (p == 3 and patient.bed)

        if not patient.ambulance and not (self.config.front_door_screen and p == 1):
            self.change_chairs(1)
            triage_priority = 1 if self.config.front_door_screen and p == 2 else 2
            yield self.after_grant(self.triage, triage_priority)
            yield self.after_grant(self.nurses, 0)
            self.change_chairs(-1)
            yield self.after(triage_time)
            self.nurses.release()
            self.triage.release()

        ready = self.now

        def first_doctor():
            if measure:
                self.wait[p].append(self.now - arrival)
                if p == 1:
                    self.p1_ready_wait.append(self.now - ready)

        bed_held = False
        if p <= 2:
            yield self.after_grant(self.beds, p)
            self.track_beds()
            bed_held = True
            bed_granted = self.now

            def initial_urgent_care():
                first_doctor()
                if p == 1 and measure:
                    self.p1_bed_wait.append(bed_granted - ready)
                    self.p1_doctor_wait.append(self.now - bed_granted)

            yield self.doctor(p, urgent, initial_urgent_care)
        else:
            self.change_chairs(1)
            yield self.after_grant(self.rooms, p)

            def exam_start():
                self.change_chairs(-1)
                first_doctor()

            yield self.doctor(p, exam, exam_start)
            lab_ready = self.now
            if patient.blood:
                yield self.after_grant(self.nurses, p)
                yield self.after(blood)
                self.nurses.release()
                lab_ready = self.now + lab
            keep_room = self.config.retain_lab_room and patient.blood
            if not keep_room:
                self.rooms.release()
                self.change_chairs(1)
            if patient.xray:
                yield self.after_grant(self.xray, p)
                if not keep_room:
                    self.change_chairs(-1)
                yield self.after(xray)
                self.xray.release()
                if not keep_room:
                    self.change_chairs(1)
            yield self.after(max(0, lab_ready - self.now))
            yield self.doctor(p, analysis)
            if not keep_room:
                yield self.after_grant(self.rooms, p)
                yield self.doctor(p, diagnosis, lambda: self.change_chairs(-1))
            else:
                yield self.doctor(p, diagnosis)
            self.rooms.release()
            if admitted:
                self.change_chairs(1)
                yield self.after_grant(self.beds, p)
                self.track_beds()
                self.change_chairs(-1)
                bed_held = True

        if bed_held:
            if p != 1 or not transfer:
                deadline = self.now + boarding
                nursing = [True]
                self.check_nurse(p, boarding, care_rng, nursing)
                while p == 1 and self.now + 60 < deadline:
                    yield self.after(60)
                    if deterioration_rng.random() < 0.2:
                        duration = 60 * deterioration_rng.betavariate(2, 4)
                        yield self.doctor(1, duration)
                yield self.after(max(0, deadline - self.now))
                nursing[0] = False
            self.beds.release()
        if measure:
            self.stay[p].append(self.now - arrival)


def arrivals(weekdays, days, factor, seed):
    rng = Random(seed)
    for day in range(days):
        sample = rng.choice(weekdays[(day + 2) % 7])
        for minute, patient in sample:
            yield day * 1440 + minute, patient
        count = len(sample) * (factor - 1)
        for _ in range(floor(count) + (rng.random() < count % 1)):
            minute, patient = rng.choice(sample)
            yield day * 1440 + max(0, min(1439.999, minute + rng.uniform(-15, 15))), patient


def repeat(weekdays, config, growth, seed):
    warmup = 7
    measured = 28
    p2_stays = [patient.hours for day_group in weekdays.values() for day in day_group
                for _, patient in day if patient.priority == 2 and patient.hours > 0]
    sim = EmergencyDepartment(config, (warmup + measured) * 1440, warmup * 1440, p2_stays)
    for i, (time, patient) in enumerate(arrivals(weekdays, warmup + measured + 7, growth, seed)):
        def register(patient=patient, patient_seed=seed * 100_000 + i):
            sim.start_patient(patient, Random(patient_seed))
        sim.post(time, register)
    for day in range(warmup, warmup + measured):
        sim.post(day * 1440, sim.record_carryover)
    sim.run()
    assert all(len(sim.wait[p]) == len(sim.stay[p]) for p in range(1, 6))
    assert sim.chairs == sim.beds.usages == 0
    return sim


def interval(repeats):
    middle = mean(repeats)
    margin = 2.13145 * stdev(repeats) / sqrt(len(repeats))  # 16 independent replications.
    return [middle, max(0, middle - margin), min(1, middle + margin)]


def simulate(weekdays, config, year):
    runs = [repeat(weekdays, config, 1.04 ** year, seed) for seed in range(1, 17)]
    targets = {1: 0, 2: 30, 3: 60, 4: 359.999999}
    result = []
    for p in range(1, 6):
        wait = [v for run in runs for v in run.wait[p]]
        stay = [v for run in runs for v in run.stay[p]]
        result.append({
            'priority': f'P{p}', 'patients': len(wait), 'wait_minutes': mean(wait),
            'los_hours': mean(stay) / 60,
            'arrival_sla_mean_and_95_interval': interval(
                [mean(v <= targets[p] + 1e-9 for v in run.wait[p]) for run in runs]
            ) if p in targets else None,
        })
    ready = interval([mean(v <= 1e-9 for v in run.p1_ready_wait) for run in runs])
    chair_max = sorted(run.daily_chair_max.get(day, 0) for run in runs for day in range(7, 35))
    bed_max = sorted(run.daily_bed_max.get(day, 0) for run in runs for day in range(7, 35))
    percentile = lambda data, p: data[ceil(len(data) * p) - 1]
    return {'year': year, 'config': asdict(config), 'acuity': result,
            'p1_ready_sla_mean_and_95_interval': ready,
            'p1_post_recognition': {
                'visits': sum(len(run.p1_ready_wait) for run in runs),
                'visits_delayed_for_bed': sum(v > 1e-9 for run in runs for v in run.p1_bed_wait),
                'visits_delayed_for_doctors': sum(v > 1e-9 for run in runs for v in run.p1_doctor_wait),
                'visits_delayed_for_both': sum(
                    bed > 1e-9 and team > 1e-9 for run in runs
                    for bed, team in zip(run.p1_bed_wait, run.p1_doctor_wait)
                ),
            },
            'chairs_daily_peak_p95': percentile(chair_max, .95),
            'chairs_daily_peak_p99': percentile(chair_max, .99), 'chairs_max': chair_max[-1],
            'beds_daily_peak_p99': percentile(bed_max, .99), 'beds_max': bed_max[-1]}


def main(source, output):
    weekdays = read_arrivals(source)
    def screened(doctors, nurses, rooms, beds, *, flags=False, retain=False, triage=1, impute=True):
        return Config(doctors, nurses, rooms, beds, flags, retain, True, 2, triage, impute)

    scenarios = [
        (0, Config(5, 4, 5, 18)),
        (5, Config(7, 4, 5, 18)),
        (5, Config(7, 4, 5, 18, front_door_screen=True)),
        (1, screened(4, 3, 5, 14)),
        (2, screened(4, 3, 5, 14)), (2, screened(5, 3, 5, 14)),
        (3, screened(5, 3, 5, 15)),
        (4, screened(5, 3, 5, 15)), (4, screened(6, 3, 5, 15)),
        (5, screened(6, 3, 5, 16)), (6, screened(6, 3, 5, 17)),
        (5, screened(5, 3, 5, 16)),
        (5, screened(6, 2, 5, 16)), (5, screened(6, 4, 5, 16)),
        (5, screened(6, 3, 4, 16)), (5, screened(6, 3, 6, 16)),
        (5, screened(6, 3, 5, 14)), (5, screened(6, 3, 5, 18)),
        (5, screened(6, 3, 5, 16, flags=True)),
        (5, screened(6, 3, 5, 16, retain=True)),
        (5, screened(6, 3, 5, 16, triage=2)),
        (5, screened(6, 3, 5, 16, impute=False)),
        (1, screened(5, 3, 5, 14, triage=2)),
        (2, screened(5, 3, 5, 14, triage=2)),
        (3, screened(6, 3, 5, 15, triage=2)),
        (4, screened(6, 3, 5, 15, triage=2)),
        (5, screened(6, 3, 5, 18, triage=2, flags=True)),
        (6, screened(6, 3, 5, 17, triage=2)),
        (5, screened(6, 4, 6, 16, triage=2, retain=True)),
        (5, screened(6, 4, 8, 16, triage=2, retain=True)),
        (1, screened(5, 2, 5, 14, triage=2)),
        (2, screened(5, 2, 5, 14, triage=2)),
        (5, screened(6, 3, 4, 16, triage=2)),
    ]
    all_results = []
    for year, config in scenarios:
        data = simulate(weekdays, config, year)
        all_results.append(data)
        print(year, config, [round(row['wait_minutes'], 2) for row in data['acuity']],
              [round(row['arrival_sla_mean_and_95_interval'][0], 4)
               for row in data['acuity'] if row['arrival_sla_mean_and_95_interval']],
              data['chairs_daily_peak_p99'], data['beds_max'], flush=True)
    with open(output, 'w', encoding='utf-8') as stream:
        json.dump(all_results, stream, indent=2)


if __name__ == '__main__':
    main(*argv[1:])
