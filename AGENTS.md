# Working in this repository — agent guidance

**This file is a redirect.** The single source of truth for project guidance, hard
rules, conventions, and documentation layout is [CLAUDE.md](CLAUDE.md). Read that
file first; everything in it applies to **every** AI agent operating on this
repository, not only to Claude Code.

`AGENTS.md` exists because some agent runtimes (notably OpenAI Codex and tools that
follow the `AGENTS.md` convention) look for that filename specifically before falling
back to `CLAUDE.md`. The repository keeps both filenames so neither runtime is left
without a guide.

## Skills

Every runtime follows [CLAUDE.md § Where to start](CLAUDE.md#where-to-start)
and the shared [skill catalogue](.claude/skills/README.md).

## Maintaining this file

Do **not** copy CLAUDE.md content into AGENTS.md. If a guidance rule needs to change,
change CLAUDE.md; the rule applies everywhere by virtue of the redirect above. The
single-source-of-truth principle ([Principles § 14](docs/standards/00-principles.md#14-single-source-of-truth))
applies here too.
