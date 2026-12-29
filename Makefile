# LearnStack — repo-root orchestrator.
#
# Run `make help` for the target list. Every recipe runs from the repo root,
# so `${VAR:-default}` interpolation in `infra/compose/dev.yml` reads the
# repo-root `.env` (the developer's copy of `.env.example`).

# /bin/bash, not `/usr/bin/env bash`: GNU Make execs SHELL without splitting
# it on whitespace, so the two-word form makes every recipe die with
# `/usr/bin/env bash: No such file or directory` under .ONESHELL. macOS
# ships make 3.81, which ignores .ONESHELL entirely - which is why this
# worked here and failed on every Linux/WSL contributor's make 4.x.
SHELL := /bin/bash
.SHELLFLAGS := -eu -o pipefail -c
.DEFAULT_GOAL := help
.ONESHELL:

# All lifecycle commands share an explicit project/files/env selection through
# scripts/compose.mjs. Normal targets use the dev stack; LEARNSTACK_COMPOSE_MODE,
# LEARNSTACK_COMPOSE_PROJECT and LEARNSTACK_COMPOSE_ENV_FILE select an explicit
# alternative. Ambient COMPOSE_* overrides never widen the selected service set.
COMPOSE_DEV   = node scripts/compose.mjs selected
COMPOSE_E2E   = node scripts/compose.mjs e2e

# Kafka, Valkey, Vault, APISIX and the two Dapr services sit behind the `gated`
# compose profile per ADR-0035: their ports ship now, their adapters land in
# Phase 11, and nothing the backend runs today calls any of them. `make dev`
# therefore starts 7 services rather than 14.
#
# Every teardown and inspection target uses `--profile '*'`, and that is not
# tidiness. Measured: `docker compose down` without the profile LEAVES a running
# profiled container behind — `down -v` too, and `--remove-orphans` does not help,
# because a profiled service is not an orphan, merely unselected. Without this,
# a developer who ran the gated stack once and then `make clean` would keep a
# Kafka broker, a Vault and their volumes, while `make ps` said the stack was
# down.
GATED_PROFILE = gated
COMPOSE_ALL   = node scripts/compose.mjs selected --profile '*'
COMPOSE_E2E_ALL = node scripts/compose.mjs e2e --profile '*'

# Colour helpers (no-op when stdout is not a TTY).
ifeq ($(shell test -t 1 && echo 1),1)
  CYAN  := \033[36m
  RESET := \033[0m
else
  CYAN  :=
  RESET :=
endif

# ─── Help ─────────────────────────────────────────────────────────────────
.PHONY: help
help: ## Show this help, listing every target and its one-line description.
	@printf "LearnStack Makefile — common targets:\n\n"
	@awk 'BEGIN {FS = ":.*?## "} /^[a-zA-Z0-9_.-]+:.*?## / {printf "  $(CYAN)%-18s$(RESET) %s\n", $$1, $$2}' $(MAKEFILE_LIST)

# ─── Dev infrastructure ───────────────────────────────────────────────────
.PHONY: public-env public-api public-web backchannel-tls
backchannel-tls: ## Create missing owned local callback TLS material (no trust or env edits).
	node scripts/setup-development-backchannel.mjs

public-env: .env ## Generate the private local renderer secret (no hosts/trust edits).
	(cd frontend && pnpm --filter @learnstack/web build:ingress)
	node scripts/public-local.mjs prepare

public-api: .env ## Start the loopback API with the paired trusted-hop configuration.
	(cd frontend && pnpm --filter @learnstack/web build:ingress)
	node scripts/public-local.mjs api

public-web: ## Start the native HTTPS renderer (manual local certificate required).
	cd frontend && pnpm --filter @learnstack/web dev

.PHONY: dev dev-gated
dev: .env ## Bring the local dev stack up (Postgres, Keycloak, SeaweedFS, …).
	$(COMPOSE_DEV) up -d
	@printf "\n$(CYAN)Stack up.$(RESET) Tail logs with: make logs\n"
	@printf "Kafka, kafka-ui, Valkey, Vault, APISIX and Dapr are behind the '$(GATED_PROFILE)' profile — $(CYAN)make dev-gated$(RESET).\n"

.PHONY: dev-gated
dev-gated: .env ## Bring the dev stack up INCLUDING the demand-gated services (Kafka, kafka-ui, Valkey, Vault, APISIX, Dapr).
	$(COMPOSE_DEV) --profile $(GATED_PROFILE) up -d
	@printf "\n$(CYAN)Full stack up.$(RESET) Nothing the backend runs today calls these — see ADR-0035.\n"

.PHONY: down
down: ## Stop the dev stack, gated services included (preserves volumes).
	$(COMPOSE_ALL) down

.PHONY: clean
clean: ## Stop the dev stack AND drop named volumes (destructive — wipes data).
	$(COMPOSE_ALL) down -v

.PHONY: logs
logs: ## Tail compose logs (Ctrl+C to detach).
	$(COMPOSE_ALL) logs -f --tail=100

.PHONY: ps
ps: ## Show service health summary, gated services included.
	$(COMPOSE_ALL) ps

.PHONY: e2e-up
e2e-up: .env ## Bring the seven default services up with the ephemeral e2e overlay.
	$(COMPOSE_E2E) up -d
	@printf "\n$(CYAN)E2E stack up.$(RESET) Data is ephemeral — every restart wipes state.\n"

.PHONY: e2e-down
e2e-down: ## Stop the e2e overlay (tmpfs volumes evaporate automatically).
	$(COMPOSE_E2E_ALL) down

# ─── Build ────────────────────────────────────────────────────────────────
.PHONY: build
build: build-backend build-frontend ## Build backend + frontend.

# Multi-line recipes that `cd` into different subdirs MUST wrap each `cd` in
# a subshell (`(cd X && …)`), because `.ONESHELL:` keeps every line of the
# recipe in the SAME shell — without subshells the cwd of line 1 leaks into
# line 2 and the second `cd <relative-path>` blows up.

.PHONY: build-backend
build-backend: ## `dotnet build` the solution.
	(cd backend && dotnet build LearnStack.slnx --nologo)

.PHONY: build-frontend
build-frontend: ## `pnpm -r build` the frontend monorepo.
	(cd frontend && pnpm -r build)

.PHONY: migrate
migrate: ## Apply every EF migration chain (platform + each module) as `learnstack_migration` (the ONLY sanctioned carrier of that credential).
	@# The Node owner selects one deployment source, validates the migration role,
	@# and confines credentials to EF/authority children after fresh Release builds.
	@# Keep dependency order explicit and cover future module chains with the glob.
	@node scripts/migrate.mjs \
		backend/src/Modules/Tenancy/LearnStack.Modules.Tenancy.Infrastructure \
		backend/src/LearnStack.Infrastructure \
		backend/src/Modules/Audit/LearnStack.Modules.Audit.Infrastructure \
		backend/src/Modules/Identity/LearnStack.Modules.Identity.Infrastructure \
		backend/src/Modules/*/LearnStack.Modules.*.Infrastructure

.PHONY: sdk
sdk: ## Regenerate @learnstack/sdk types from the committed v1 snapshot.
	@# No running API is needed. Contract tests verify this snapshot against Program.
	@# LEARNSTACK_OPENAPI=<url-or-path> is a diagnostic override; CI uses the snapshot.
	(cd frontend && pnpm --filter @learnstack/sdk generate)

# ─── Tests ────────────────────────────────────────────────────────────────
.PHONY: test
.NOTPARALLEL:   # `test` installs before it tests, `seed` migrates before it seeds, and
                # several recipes drive the same compose project. Under `make -j` those
                # prerequisites would start together, and the first thing to fail would be
                # a restore racing the build that needs it.

test: install test-backend test-frontend test-scripts ## Run backend, frontend and local tooling tests.

.PHONY: test-scripts
test-scripts: ## Check demo setup, connection-string handling and seed administration.
	node --test scripts/demo-database.test.mjs scripts/demo-dotnet-owner.test.mjs scripts/seed-admin-origins.test.mjs scripts/local-tooling.test.mjs
	@# `install` first, and it is not belt and braces: on a clean checkout
	@# `test-frontend` runs vitest out of `frontend/apps/web/node_modules`, which does
	@# not exist until `pnpm install` has run — the failure is a missing binary rather
	@# than a red test, which reads as "the repository is broken". Both halves of
	@# `install` are idempotent and fast once warm.

.PHONY: test-backend
test-backend: ## `dotnet test` — every suite, INCLUDING the Docker-bound ones CI splits across two jobs.
	(cd backend && dotnet test LearnStack.slnx --nologo)

.PHONY: test-integration
test-integration: ## Just the LearnStack.Tests.Integration assembly (a subset of test-backend).
	@# From Phase 02a Packet 6 this assembly holds BOTH kinds: WebApplicationFactory
	@# HTTP tests that need no Docker, and Testcontainers tests carrying
	@# [Trait("Requires","Docker")]. CI splits them across two jobs by that trait;
	@# this target and `make test-backend` run both, because a developer's machine
	@# has the daemon CI has to arrange for. Narrow with
	@# `--filter "Requires!=Docker"` when Docker is down.
	(cd backend && dotnet test tests/LearnStack.Tests.Integration/LearnStack.Tests.Integration.csproj --nologo)

.PHONY: test-frontend
test-frontend: ## Guarded workspace Vitest run (nonempty, zero skips/todos).
	(cd frontend && pnpm test)

# ─── Lint / format ────────────────────────────────────────────────────────
.PHONY: lint
lint: lint-backend lint-frontend lint-docs ## Run linters (backend dotnet-format check + frontend ESLint + documentation guards).

.PHONY: lint-backend
lint-backend: ## `dotnet format` verify (no changes — fails on diff).
	(cd backend && dotnet format LearnStack.slnx --verify-no-changes --no-restore)

.PHONY: lint-frontend
lint-frontend: ## `pnpm -r lint` (Next/ESLint).
	(cd frontend && pnpm -r lint)

.PHONY: lint-docs
lint-docs: ## Whole-tree Markdown fragment audit, roadmap structure and current delivery log indexes (ADR-0069).
	python3 scripts/markdown-fragment-audit.py
	python3 scripts/roadmap-structure.py
	python3 scripts/delivery-log-index.py
	python3 scripts/test-catalogue-references.py
	python3 scripts/catalogue-references.py

.PHONY: docs-index
docs-index: ## Regenerate the index that opens each delivery log (ADR-0069).
	python3 scripts/delivery-log-index.py --write

.PHONY: format
format: ## Apply formatters in place (backend dotnet-format + frontend prettier).
	(cd backend && dotnet format LearnStack.slnx --no-restore)
	@# One invocation from `frontend/`, not `pnpm -r exec`: that runs prettier once
	@# per package with the PACKAGE as its working directory, where
	@# frontend/.prettierignore is not found — measured, it reformatted the
	@# generated SDK schema every run.
	(cd frontend && pnpm exec prettier --write .)

# ─── Typecheck (frontend) ─────────────────────────────────────────────────
.PHONY: typecheck
typecheck: ## `pnpm -r typecheck` (tsc --noEmit across the monorepo).
	(cd frontend && pnpm -r typecheck)

.PHONY: demo wait-postgres
DEMO_MODE ?= local
export DEMO_MODE
demo: ## Start the seeded production demo in the foreground (local or ci).
	node scripts/demo.mjs

wait-postgres: ## Wait for the selected stack's PostgreSQL before migrations.
	node scripts/wait-compose.mjs --postgres

# ─── Seed ─────────────────────────────────────────────────────────────────
.PHONY: seed seed-config seed-admin-origins
seed seed-admin-origins seed-config: export LEARNSTACK_SEED_PREFLIGHT = 1
seed-config: .env ## Validate the selected seed configuration without starting services.
	./scripts/seed.sh --validate-config

seed: .env ## Start the selected stack, migrate, and converge application data and the development realm.
	@# The Node owner runs dev/wait/migrate with a credential allowlist. Making
	@# them prerequisites here would leak inherited Keycloak secrets into EF.
	./scripts/seed.sh

seed-admin-origins: .env ## Explicitly adopt the two fixed administration hosts after verified warm seed.
	./scripts/seed.sh --adopt-admin-origins

# ─── Bootstrap ────────────────────────────────────────────────────────────
.PHONY: install
install: .env hooks ## Restore .NET tools, NuGet and frontend packages and activate git hooks.
	(cd backend && dotnet tool restore)
	(cd backend && dotnet restore LearnStack.slnx)
	node frontend/scripts/install-frontend.mjs

.PHONY: hooks
hooks: ## Activate the repo's pre-commit hook (.githooks/pre-commit).
	@git config core.hooksPath .githooks
	@printf "$(CYAN)git hooks → .githooks/ (pre-commit: dotnet format *.cs | prettier frontend/ | web staged lint + SDK/UI lint | leakwatch if present)$(RESET)\n"

# ─── Env scaffolding ──────────────────────────────────────────────────────
# `.env` is gitignored. On first run the bootstrap creates it from the
# template with installation-specific client, audit and encryption keys.
# `touch .env` afterward keeps the timestamp ahead of `.env.example` so the
# rule does not re-fire on every invocation after a rebase shifts mtimes.
.env: .env.example scripts/development-env.mjs
	@node scripts/development-env.mjs
	@test -s .env || { echo "Missing development environment. Check the pinned Node.js version." >&2; exit 1; }
	@touch -c .env
	@printf "$(CYAN).env ready.$(RESET)\n"
