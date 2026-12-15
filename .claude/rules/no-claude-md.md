# Instructions live in `.claude/rules`, never in CLAUDE.md or AGENTS.md

- Every instruction for agents working on this repository is a rule file in `.claude/rules`, one topic per file. Rules
  that apply only to some files carry a `paths` list in their front matter; the others load always.
- No `CLAUDE.md` and no `AGENTS.md` anywhere in the repository, in any folder and in any case. Don't create one, and
  don't put instructions in one; a new instruction is a new rule file or a line in the rule file on its topic.
