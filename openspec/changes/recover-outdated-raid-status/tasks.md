## 1. API

- [x] 1.1 Read answers an observation that can't be projected as never observed (409)
- [x] 1.2 Refresh answers 503 when only such an observation is left to return

## 2. Tests

- [x] 2.1 Integration test: a hit on a moved boss reads as 409, refreshes to 503 in the cooldown and while Tacticus is down, then recovers
- [x] 2.2 Integration test: an unknown season config reads as 409
