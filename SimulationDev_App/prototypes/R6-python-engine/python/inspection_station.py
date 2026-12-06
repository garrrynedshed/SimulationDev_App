"""A custom element: inspectors check each part and send it to Pass or Fail."""
from collections import deque

from simkit import Element


class InspectionStation(Element):
    ports = ("Pass", "Fail")
    parameters = {"inspectors": 1, "inspection_seconds": 60.0, "time_varies": False, "fail_chance": 0.1}

    def setup(self):
        self.waiting = deque()
        self.busy = 0
        self.times = self.stream("inspection time")
        self.outcomes = self.stream("pass or fail")

    def on_enter(self, part):
        if self.busy < self.inspectors:
            self.start(part)
        else:
            self.waiting.append(part)

    def start(self, part):
        self.busy += 1
        seconds = self.inspection_seconds
        if self.time_varies:
            seconds = self.times.expovariate(1 / seconds)
        self.after(seconds, part)

    def on_timer(self, part):
        self.busy -= 1
        if self.waiting:
            self.start(self.waiting.popleft())
        part["inspections"] = part["inspections"] + 1 if part.Has("inspections") else 1
        self.send(part, "Fail" if self.outcomes.random() < self.fail_chance else "Pass")
