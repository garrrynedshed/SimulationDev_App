"""User code on an element: read and set attributes, then choose the way out."""


def on_exit(element, part):
    weight = part["weight"]
    part["checks"] = part["checks"] + 1
    part["cost"] = 1.5 + 0.02 * weight
    if weight > 58:
        return "Reject"
    return "Accept"
