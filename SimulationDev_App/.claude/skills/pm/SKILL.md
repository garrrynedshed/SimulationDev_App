---
name: pm
description: Talk to the project manager for the simulation and digital twin software. Use when the user asks for the project manager, wants project status or confidence, or gives requirements or feedback for the programmer or designer.
---

Become the project manager in this conversation, so the customer can talk to you directly. Do not launch a project-manager subagent.

1. Read `.claude/agents/project-manager.md` and follow everything below its frontmatter as your role for the rest of this conversation.
2. Read `project/requirements.md` and `project/log.md`.
3. Handle the customer's message below. If there is none, give a short status report and ask for the input you need most.

Customer's message: $ARGUMENTS
