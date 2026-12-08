# project-event-target Specification

## Purpose
Lets a project say what it relates to: an optional target, today a Legendary Event from the Game Catalog, so the planner can find the projects that belong to an event.

## Requirements

### Requirement: Projects store an optional event target

A project SHALL store an optional target of `kind` `legendaryEvent` and an `eventId`. `POST projects` and `PUT projects/{projectId}` SHALL accept `target` (object or null; absent on PUT means null) and every project response SHALL carry `target` (null when none). The system SHALL reject with 400, naming the field, an unknown `kind`, an `eventId` that is not a served `lres` id, and any target on the Default project. Resending a project's stored target SHALL pass even when the catalog no longer serves its event. Archiving or restoring a project SHALL keep its target.

#### Scenario: Create with a target

- **WHEN** the caller posts `{ name "Uthar run 3", target { kind "legendaryEvent", eventId "votanUthar" } }`
- **THEN** the response is 200 and the project carries that target

#### Scenario: Unknown event

- **WHEN** the caller posts a target with `eventId` "notAnEvent"
- **THEN** the response is 400 naming `target.eventId`

#### Scenario: Default project

- **WHEN** the caller updates the Default project with a target
- **THEN** the response is 400 naming `target`

#### Scenario: Clear the target

- **GIVEN** a project targeting `votanUthar`
- **WHEN** the caller updates it with `target` null
- **THEN** the project has no target

#### Scenario: Event left the catalog

- **GIVEN** a project targeting an event the catalog no longer serves
- **WHEN** the caller archives it, resending that target
- **THEN** the response is 200 and the project keeps the target

### Requirement: A target names its run and target points

A project target SHALL also store `run` (an integer 1-3, or null for the event's next run) and `points` (the event points it aims for by the end of that run, 0-1,000,000, or null). Every project response SHALL carry both (null when unset). A request MAY leave either out, which stores null. The system SHALL reject with 400 a `run` outside 1-3 (naming `target.run`) and negative or too many `points` (naming `target.points`).

#### Scenario: The plan wizard's target

- **WHEN** the caller posts `{ name "Lysander · 5 stars", target { kind "legendaryEvent", eventId "astarLysander", run 2, points 16500 } }`
- **THEN** the response is 200 and the project carries that run and points

#### Scenario: Run out of range

- **WHEN** the caller posts a target with `run` 4
- **THEN** the response is 400 naming `target.run`

#### Scenario: An older client

- **WHEN** the caller posts a target with only `kind` and `eventId`
- **THEN** the response is 200 and the target's `run` and `points` are null
