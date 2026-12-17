# SkillMatch AI

SkillMatch AI helps identify employees whose skills and experience align with software project requirements. It
combines traditional qualification checks with AI-powered matching to provide relevant, explainable recommendations.

**[Live demo](https://dm8ayqxqsdwpp.cloudfront.net)**

The online demo runs on AWS. You can browse employees and projects, run live matching, read the explanation behind each
score and explore the evaluation dashboard. It is read-only and uses fictional data. The full application runs locally and
adds data management and optional AI skill extraction.

## Features

- **Employees and projects:** search, create, edit and archive profiles and projects. A shared skills catalog
  understands aliases, such as K8s for Kubernetes.
- **Compare matches:** traditional, AI-powered and hybrid matching side by side, with an explanation for every score.
- **AI skill extraction:** Claude suggests skills from a description, and you review each one.
- **Evaluation results:** a dashboard showing how the three matching approaches performed.
- **System status:** a plain-language check of the database, local AI and optional Claude connection.

## How matching works

1. **Required qualifications.** Only employees with every required skill are considered, plus any minimum
   experience or availability the project sets.
2. **Traditional matching** gives each of them a compatibility score from required skills, preferred skills and
   years of experience.
3. **AI-powered matching** measures how closely an employee's previous work relates to the project description,
   using a local embedding model.
4. **Hybrid matching** combines the two: 60% traditional and 40% AI-powered.
5. **Results** are ranked, and each one shows how its score was calculated.

Scores are not probabilities. Similarity alone never proves that someone has a skill, so required skills are always
checked against the skills confirmed in a profile. The exact rules are in [AI matching](docs/AI_MATCHING_SPEC.md).

## Technology

React, TypeScript, Vite and Material UI; ASP.NET Core (.NET 10) and EF Core; PostgreSQL 17 with pgvector in Docker;
Ollama with EmbeddingGemma for local embeddings; the Claude API (optional) for skill extraction.

The online demo runs with Docker Compose and Caddy on a single Amazon EC2 server behind CloudFront, defined with
CloudFormation. [Deployment](docs/DEPLOYMENT.md) covers the architecture, security, performance and cost.

## Getting started

To run the full application on your computer:

**Prerequisites:** .NET SDK 10, Node.js 24, Docker Desktop and Ollama with the embedding model
(`ollama pull embeddinggemma`). Every service listens on 127.0.0.1 only. [Local setup](docs/LOCAL_SETUP.md) covers
installation, configuration options, the command-line tool and troubleshooting.

One-time setup, from the repository root (fish shell):

```fish
# Database password (kept in the ignored .env file) and database
test -e .env; or begin; printf 'POSTGRES_PASSWORD=%s\n' (openssl rand -hex 24) > .env; chmod 600 .env; end
docker compose up -d db

# Connection strings, stored in .NET user-secrets (never in Git)
set -l PGPW (string replace 'POSTGRES_PASSWORD=' '' (grep '^POSTGRES_PASSWORD=' .env))
dotnet user-secrets set "ConnectionStrings:SkillMatch" "Host=127.0.0.1;Port=5433;Database=skillmatch;Username=skillmatch;Password=$PGPW" --project src/backend/SkillMatch.Api
dotnet user-secrets set "ConnectionStrings:SkillMatchTest" "Host=127.0.0.1;Port=5433;Database=skillmatch_test;Username=skillmatch;Password=$PGPW" --project src/backend/SkillMatch.Api
set -e PGPW

# Build, create the tables and load the demo data
dotnet tool restore
dotnet build SkillMatch.slnx
dotnet run --project src/backend/SkillMatch.Cli -- migrate
dotnet run --project src/backend/SkillMatch.Cli -- seed

# Frontend dependencies
cd src/frontend; npm ci; cd ../..
```

**Optional Claude key** for AI skill extraction. Everything else works without it. The key is entered without being
displayed and is stored only in user-secrets:

```fish
read -s -P "Anthropic API key: " k; and dotnet user-secrets set "Anthropic:ApiKey" "$k" --project src/backend/SkillMatch.Api >/dev/null; set -e k
```

Start the application in two terminals, each opened in the repository root:

```fish
dotnet run --project src/backend/SkillMatch.Api    # terminal 1: API on http://127.0.0.1:5080
cd src/frontend; npm run dev                       # terminal 2: open http://127.0.0.1:5173
```

Stop with `Ctrl+C`, then `docker compose stop`. Never run `docker compose down -v`, which deletes all local data.
A second copy of the repository on the same computer shares the database and user-secrets; see
[Local setup](docs/LOCAL_SETUP.md) before creating one.

## Using the application

The online demo leaves out creating, editing, archiving and AI skill extraction.

- **Employees** and **Projects** list the records. Open one to see its skills, or edit it. Archived records are
  hidden and never matched.
- **Compare matches:** choose a project and select **Run matching**. Traditional and hybrid results appear side by
  side; **Show score explanation** shows how a score was calculated, and a switch adds an AI-powered column. Ten
  projects are reserved for testing and can't be matched; try a development project such as *Internal Developer
  Portal Refresh*.
- **Evaluation** shows the [evaluation results](#evaluation-results). **System status** shows whether each service
  is available.

### AI skill extraction

Claude identifies skills mentioned in an employee's experience or a project's description. This optional feature
needs an Anthropic API key (see "Getting started").

1. Open or create an employee profile or project and enter the experience or description text.
2. Select **Extract skills**.
3. Review each suggestion: accept it, choose a different skill, or reject it. Accepting adds the skill to the form;
   for projects, choose whether it is required or preferred.
4. Select **Save** to store the changes.

Extraction sends the submitted text to Anthropic, and API charges may apply.

## Evaluation results

The three matching approaches were compared on 10 projects reserved for testing, using fictional employee profiles
and projects. Averages across the ten test projects:

- 94% of the top-five hybrid recommendations were suitable, compared with 90% for traditional matching and 92% for
  AI-powered matching.
- Hybrid matching improved recommendation ordering in 7 of 10 test projects.
- No top-five recommendations were missing required skills.

The [evaluation](docs/EVALUATION_RESULTS.md) explains the method and limitations.

## Testing

Each block starts and ends in the repository root:

```fish
# Backend (the database container must be running)
dotnet test --solution SkillMatch.slnx

# Frontend
cd src/frontend; npm run typecheck; npm run lint; npm test; cd ../..

# Browser tests, on their own servers and a separate database
bash scripts/e2e-db-reset.sh --confirm-reset
cd src/frontend; npm run e2e; cd ../..
```

The [test plan](docs/TEST_PLAN.md) describes what is covered and the latest results.

## Documentation

| Document | Contents |
|---|---|
| [Local setup](docs/LOCAL_SETUP.md) | Installation, configuration, command-line tool, troubleshooting |
| [Product requirements](docs/PRD.md) | Purpose, features and scope |
| [Architecture](docs/ARCHITECTURE.md) | Components and how they fit together |
| [AI matching](docs/AI_MATCHING_SPEC.md) | Matching rules, scores, embeddings and skill extraction |
| [API](docs/API_SPEC.md) and [database](docs/DATABASE_SCHEMA.md) | Developer reference |
| [Interface](docs/UI_SPEC.md) | Pages, behavior and visual design |
| [Security](docs/SECURITY.md) | Safeguards and data handling |
| [Deployment](docs/DEPLOYMENT.md) | The online demo on AWS: architecture, procedures, performance and cost |
| [Test plan](docs/TEST_PLAN.md) | Tests, commands and results |
| [Evaluation](docs/EVALUATION_RESULTS.md) and its [technical reference](docs/EVALUATION_PLAN.md) | The matching comparison and how it was run |
| [Decisions](docs/DECISIONS.md) | Design decisions |
