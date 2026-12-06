"""The M/M/1 model in plain Python: a general engine built like Engine.cs, without C#.

plain_mm1.py speed SEED ENTITIES [hook]   prints events and seconds taken, on one processor
plain_mm1.py check SEED REPS WARMUP_S MEASURED_S   prints the average wait of each replication
"""
import heapq
import multiprocessing
import random
import sys
import time
from collections import deque


class Entity:
    __slots__ = ("created_at", "entered_at", "attributes")

    def __init__(self, now):
        self.created_at = self.entered_at = now
        self.attributes = {}


class Simulation:
    def __init__(self, seed):
        self.seed, self.now, self.warmup, self.sequence, self.event_count = seed, 0, 0, 0, 0
        self.created = self.disposed = 0
        self.events, self.moves = [], deque()

    def schedule(self, delay, element, entity):
        self.sequence += 1
        heapq.heappush(self.events, (self.now + delay, self.sequence, element, entity))

    def run(self, end):
        events, moves = self.events, self.moves
        while events and events[0][0] <= end:
            self.now, _, element, entity = heapq.heappop(events)
            self.event_count += 1
            element.timer(entity)
            while moves:
                target, entity = moves.popleft()
                target.enter(entity)


class Element:
    on_exit = None

    def __init__(self, sim, name, mean_seconds=0):
        self.sim, self.next = sim, {}
        self.rng, self.rate = random.Random(f"{sim.seed}/{name}"), mean_seconds and 1 / mean_seconds

    def sample(self):
        return round(self.rng.expovariate(self.rate) * 1e6)

    def enter(self, entity):
        entity.entered_at = self.sim.now
        self.arrive(entity)

    def send(self, entity, port):
        if self.on_exit:
            port = self.on_exit(self, entity) or port
        self.sim.moves.append((self.next[port], entity))


class Create(Element):
    attributes = {}

    def timer(self, _):
        sim = self.sim
        sim.created += 1
        entity = Entity(sim.now)
        entity.attributes.update(self.attributes)
        sim.schedule(self.sample(), self, None)
        self.send(entity, "Out")


class Process(Element):
    def __init__(self, sim, name, mean_seconds, capacity):
        super().__init__(sim, name, mean_seconds)
        self.free, self.waiting, self.in_service, self.waits, self.wait_sum = capacity, deque(), 0, 0, 0

    def arrive(self, entity):
        if self.free:
            self.free -= 1
            self.begin(entity)
        else:
            self.waiting.append(entity)

    def begin(self, entity):
        sim = self.sim
        self.in_service += 1
        if sim.now > sim.warmup:
            self.waits += 1
            self.wait_sum += sim.now - entity.entered_at
        sim.schedule(self.sample(), self, entity)

    def timer(self, entity):
        self.in_service -= 1
        if self.waiting:
            self.begin(self.waiting.popleft())
        else:
            self.free += 1
        self.send(entity, "Out")


class Dispose(Element):
    def arrive(self, entity):
        self.sim.disposed += 1


def hook(element, part):
    attributes = part.attributes
    weight = attributes["weight"]
    attributes["checks"] = attributes["checks"] + 1
    attributes["cost"] = 1.5 + 0.02 * weight
    if weight > 58:
        return "Reject"
    return "Accept"


def mm1(seed, warmup_seconds, measured_seconds, with_hook=False):
    sim = Simulation(seed)
    sim.warmup = warmup_seconds * 1e6
    arrivals, server, out = Create(sim, "Arrivals", 100), Process(sim, "Server", 80, 1), Dispose(sim, "Out")
    arrivals.next["Out"] = server
    server.next = {"Out": out, "Accept": out, "Reject": out}
    if with_hook:
        arrivals.attributes = {"weight": 55.0, "checks": 0.0}
        server.on_exit = hook
    sim.schedule(arrivals.sample(), arrivals, None)
    sim.run((warmup_seconds + measured_seconds) * 1e6)
    if sim.created != sim.disposed + server.in_service + len(server.waiting):
        raise RuntimeError("entities lost")
    return sim, server


def average_wait(job):
    _, server = mm1(*job)
    return server.wait_sum / server.waits / 1e6


if __name__ == "__main__":
    mode, seed, count = sys.argv[1], sys.argv[2], int(sys.argv[3])
    if mode == "speed":
        start = time.perf_counter()
        sim, _ = mm1(seed, 0, count * 100, "hook" in sys.argv)
        print(sim.event_count, time.perf_counter() - start)
    else:
        warmup, measured = float(sys.argv[4]), float(sys.argv[5])
        with multiprocessing.Pool(8) as pool:
            print(*pool.map(average_wait, [(f"{seed}/{r}", warmup, measured) for r in range(count)]))
