## 1. API

- [x] 1.1 Read answers an observation that can't be projected as never observed (409)
- [x] 1.2 Refresh answers 503 when only such an observation is left to return
- [x] 1.3 Refresh skips hits outside the season config, unless no boss hit fits
- [x] 1.4 Current position comes from the latest boss hit that fits the config
- [x] 1.5 Follow-ups run when the saved observation can't be projected

## 2. Tests

- [x] 2.1 Integration test: a hit on a moved boss reads as 409, refreshes to 503 in the cooldown and while Tacticus is down, then recovers
- [x] 2.2 Integration test: an unknown season config reads as 409
- [x] 2.3 Integration tests: a refresh recovers when the latest boss hit is on a moved boss, whether or not Tacticus still returns it, and stays 502 when no boss hit fits
- [x] 2.4 Integration test: the ended season is read though the live observation can't be shown
