"""User code that is easy to make unrepeatable: shared random numbers, a module variable and a set of text."""
import random

seen = 0


def on_exit(element, part):
    global seen
    seen += 1
    first_name = next(iter({"red", "green", "blue", "yellow", "black"}))
    if random.random() < 0.1 + 0.02 * len(first_name) + (0.1 if seen % 7 == 0 else 0):
        return "Again"
