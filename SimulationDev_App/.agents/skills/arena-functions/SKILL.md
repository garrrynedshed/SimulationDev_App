---
name: arena-functions
description: Interpret Arena expression syntax, named expressions, and math, lookup, string, and user-coded functions when helping a Line Simulator programmer understand or compare an Arena model.
---

# Arena expressions and functions

Use Rockwell Automation's *Arena Variables Guide*, publication ARENAV-RM001I-EN-P, Arena 13.00. The guide describes Arena and SIMAN expression semantics. Page numbers below are printed page numbers.

1. Identify where the expression is evaluated. A Decide condition routes an entity, an Assign changes eligible state, and an output or animation expression reads a value for display or collection. A named expression returns a computed numeric or string value when referenced. Assignable storage is covered in the [Arena variables skill](../arena-variables/SKILL.md) (pp. 1, 28–30).
2. Resolve each operand by kind. `NSYM(Name)` returns a construct number. A bare named expression returns its evaluated value. `EXPR` takes an expression number and any required indices, so use a form such as `EXPR(NSYM(ServiceRule))` for indirect scalar access (pp. 28–29).
3. Check the exact operator or function behavior. Arena documents `==` for equality, `=` for assignment, `&&` for conjunction, and `||` for disjunction. Parenthesize mixed conditions when porting them. `MN` and `MX` accept multiple values. `AINT` truncates and `ANINT` rounds to the nearest integer. `LN` is natural log and `LOG` is common log. `AMOD` uses real operands and a quotient truncated toward zero, while `MOD` truncates both operands first (pp. 35–37).
4. Separate pure arithmetic from simulation lookups and extension code. `TF(TableId, x)` evaluates a table function. `UF(number)` calls a user-coded routine and returns a real value. `Eval(text)` evaluates an Arena expression contained in a string. Treat the last two as separate capabilities when mapping to Line Simulator. Use Arena's documented signature and a small example to verify any claim of equivalent behavior (p. 29 and Chapter 3).

Example for a code review. `MX(0, PlannedQty - CompletedQty)` reads two operands and clamps the result to zero. Determine whether each operand is per entity, shared model state, or a calculated expression before translating it. When comparing with Line Simulator, identify the expression entry field, parser or runtime, supported types and functions, error behavior, and evaluation event. Compare actual results on the same inputs before claiming equivalent syntax or behavior.
