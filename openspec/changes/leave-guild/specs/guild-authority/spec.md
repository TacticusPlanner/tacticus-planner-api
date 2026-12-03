## ADDED Requirements

### Requirement: Any linked member may leave their guild in Planner

`DELETE guild/membership` SHALL unlink the caller from the roster row they are linked to, with no upstream call and no role check, and answer 204. It SHALL clear the row's profile link, linked name, last active in Planner and verification, as the stale-link path of a sync does, and change nothing else: the guild, its roster rows, the other members' links and the raid history stay. It SHALL answer 204 without changes when the caller is linked to no guild. The guild's next successful sync SHALL link the caller again while they are still on its Tacticus roster.

#### Scenario: Member whose guild key is rejected leaves

- **GIVEN** a plain member of a registered guild whose stored Guild API key Tacticus now rejects
- **WHEN** they send `DELETE guild/membership`
- **THEN** the response is 204, no upstream request is made, `GET guild` answers `unregistered` for them, and the guild is still registered for its leader

#### Scenario: Leader leaves without deleting the guild

- **GIVEN** the Leader of a registered guild whose stored key Tacticus rejects
- **WHEN** they send `DELETE guild/membership`
- **THEN** the response is 204, they are unregistered, and the other members still see the guild

#### Scenario: Leaving frees the caller to register another guild

- **GIVEN** a Leader who left their guild in Planner and leads another guild in Tacticus
- **WHEN** they register the other guild
- **THEN** the registration succeeds and `GET guild` answers with the new guild

#### Scenario: A member still in the guild is linked again

- **GIVEN** a member who left in Planner but is still on the guild's Tacticus roster
- **WHEN** a leader syncs the guild
- **THEN** the member is linked to the guild again

#### Scenario: No guild to leave

- **GIVEN** a caller linked to no guild
- **WHEN** they send `DELETE guild/membership`
- **THEN** the response is 204
