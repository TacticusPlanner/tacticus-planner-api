# project-raid-order Specification

## Purpose

Lets each project follow the account's raid order or have its own, which clients plan with.

## Requirements

### Requirement: A project stores its own raid order

Every project, the Default project included, SHALL have a raid order: `Account` (follow the account's setting), `ByPriority` or `Combined`. A project created without one SHALL get `Account`, and projects stored before this setting SHALL read as `Account`. Create, update, list and the staging transfer SHALL carry it. An unknown value SHALL be rejected with 400. The API only stores the choice; clients plan with it.

#### Scenario: A new project

- **WHEN** a client creates a project without a raid order
- **THEN** the project's raid order is `Account`

#### Scenario: A combined project

- **WHEN** a client sets a project's raid order to `Combined`
- **THEN** the project list returns `Combined` for it

#### Scenario: An older client edits the project

- **GIVEN** a project whose raid order is `Combined`
- **WHEN** an update leaves the raid order out
- **THEN** it stays `Combined`

#### Scenario: Transfer to staging

- **GIVEN** a project whose raid order is `Combined`
- **WHEN** the account is transferred to staging
- **THEN** the project there is `Combined` too
