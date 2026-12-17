# Product requirements

## Problem

Matching people to projects by exact skill names misses relevant experience that is described in different words,
while purely text-based similarity can recommend people who lack essential skills.

## Purpose

SkillMatch AI shows how traditional skill matching and AI-powered matching can work together. For a fictional
software organization, it recommends employees for a project, explains every score, and measures whether combining
the two approaches improves recommendations.

## Users and journey

A manager using the application:

1. opens the seeded employee and project directories;
2. creates or edits employees and projects, optionally using AI skill extraction and confirming each suggestion;
3. compares traditional and hybrid matching for a project and reads the score explanations;
4. reviews the evaluation results.

## Functional requirements

| ID | Requirement |
|---|---|
| FR-01 | Employees: list, search, filter, view, create, edit and archive fictional profiles with a summary, experience text and structured skills. Changes persist and validation errors are visible. |
| FR-02 | Projects: list, view, create, edit and archive projects with a description, required and preferred skills, optional minimum years of experience and an optional "availability required" flag. |
| FR-03 | Skills catalog with canonical names and aliases, optional proficiency, skill years and certifications. Duplicate aliases are prevented; Java is distinct from JavaScript. |
| FR-04 | Traditional matching ranks employees who meet the requirements, with skill and experience components, without any external AI. |
| FR-05 | Local embeddings (validated, never silently truncated), exact pgvector similarity and detection of outdated embeddings. An AI-powered-only ranking is available for comparison. |
| FR-06 | Hybrid matching combines traditional and AI-powered scores with the same qualification checks, using a fixed weight of 0.60 traditional. No recommendation may miss a required skill. |
| FR-07 | Each result shows its rank, total and component scores, matched and missing skills, confirmed evidence and limitations. |
| FR-08 | Claude extracts skills from employee experience and project descriptions, each backed by a quote from the text. Nothing is invented. |
| FR-09 | The person accepts, changes or rejects each suggestion; only the normal Save stores confirmed skills. |
| FR-10 | Separate embedding and text-generation provider interfaces, configurable model IDs, and test-only fake providers. |
| FR-11 | Traditional matching keeps working when Ollama or Claude is unavailable, with a clear status. A fallback is never shown as a hybrid result. |
| FR-12 | Side-by-side comparison and a reproducible evaluation with manually reviewed suitability ratings, fixed evaluation settings, real measurements and JSON/CSV results stored as versioned files. |
| FR-13 | Repeatable local setup: migrations, seed data, health checks and setup documentation. |
| FR-14 | Unit, integration and browser tests for data management, matching, vector search, AI validation and fallback behavior. |
| FR-15 | Fictional data, a fictional-data notice on every page, backend-only secrets, and loopback-only services when running locally. |
| FR-20 | A public, read-only online demo with browsing, live matching, score explanations and the evaluation results. Visitors can't change data, generate embeddings or use skill extraction. |

## Scope

**Included:** the full application, running locally on one computer for a single user, and a read-only
[online demo](DEPLOYMENT.md).

**Not included:** automatic assignments or other personnel decisions, real employee data, login and multi-user
access, online data management, and integrations with other systems.

**Possible future additions** (not implemented):

| ID | Addition |
|---|---|
| FR-16 | An optional Claude-written explanation that paraphrases the computed evidence, without changing scores or ranks |
| FR-17 | A dashboard with real counts and evaluation summaries |
| FR-18 | Natural-language expert search using the same embeddings |
| FR-19 | A skill-gap view of near matches (clearly not qualified) and employee-to-project search |
| — | Data management: an alias management screen, unarchiving records, and protection against conflicting simultaneous edits |
| — | Hosting the full application online, which would first need authentication, authorization and a security review |

## Quality expectations

- Keyboard-accessible, labeled controls; responsive layouts; clear loading, empty and error states.
- Bounded, cancellable AI requests with timeouts; logs without prompts, text or secrets.
- Durable data: seeding never overwrites edits, and nothing destructive runs from the browser.
- Performance is measured, not promised. Exact vector search is used at this data size.
