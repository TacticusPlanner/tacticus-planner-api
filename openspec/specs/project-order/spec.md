# project-order Specification

## Purpose
The order a profile's projects are listed in, and how the player rearranges it. Display order only: it never changes goal priority, membership or the projects themselves.

## Requirements

### Requirement: Projects are listed in the player's order

`GET projects` SHALL list the Default project first, then every other project by its sort order ascending, ties broken by creation time. A project created after the profile's existing ones SHALL be listed last. A profile that never reordered SHALL see its projects in creation order.

#### Scenario: New projects go to the bottom

- **GIVEN** a profile whose custom projects are listed C, A, B
- **WHEN** it creates project D
- **THEN** the list is the Default project, then C, A, B, D

### Requirement: The player reorders projects with the complete list

`PUT projects/order` SHALL take `projectIds`, the exact, duplicate-free set of the caller's non-archived projects other than the Default project, in the desired order, and SHALL list them in that order afterwards. The Default project SHALL stay first and SHALL NOT be part of the request. A request that repeats a project SHALL be a 409 `projectOrderDuplicate`; one whose set differs from the current set (a project missing, added, archived, of another profile, or the Default project) SHALL be a 409 `projectOrderSetMismatch`. Both SHALL change nothing and carry the current order under `current` as `{ projectIds }`. The check and the write SHALL run under the profile lock. A reorder SHALL change no other field of any project, its revision included, so an edit loaded before the reorder still saves.

#### Scenario: Move a project to the top

- **GIVEN** custom projects listed A, B, C
- **WHEN** the caller sends `PUT projects/order` with C, A, B
- **THEN** the response is 200 with C, A, B and the list is the Default project, then C, A, B

#### Scenario: Stale set

- **GIVEN** custom projects A and B
- **WHEN** the caller sends `PUT projects/order` with only B
- **THEN** the response is 409 `projectOrderSetMismatch` with `current` A, B and nothing changes

#### Scenario: An edit loaded before a reorder still saves

- **GIVEN** the caller loaded project A at revision 3
- **WHEN** it reorders the projects and then saves A with revision 3
- **THEN** the save succeeds

### Requirement: Archived projects keep their place

Archiving a project SHALL keep its sort order, and reorders SHALL leave archived projects' sort order unchanged, so a restored project returns near where it was rather than at the bottom.

#### Scenario: Restore after a reorder

- **GIVEN** custom projects A, B, C, of which B is archived, then A and C are reordered to C, A
- **WHEN** B is restored
- **THEN** the list is the Default project, then C, A, B
