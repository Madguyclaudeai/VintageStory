# Sawmill Rebuild (blueprint test)

A test piece, not a replacement for `mods/Sawmill`: the sawmill built again from its blueprint alone, to see what the blueprint fails to say. The list is in [CHOICES.md](CHOICES.md).

- Build: `VINTAGE_STORY=<1.23.0-pre.5 install> dotnet build -c Release`, gives `bin/SawmillRebuild.zip`.
- Test: `tests/SawTest/run.sh`.
- Shapes and sound: `python3 tools/make_assets.py`.

## Adding things to saw
Any mod can ship `assets/<modid>/config/sawing/<name>.json`:

```json
[ { "input": { "type": "item", "code": "game:bone" }, "output": { "type": "item", "code": "mymod:bonestrip", "quantity": 2 }, "seconds": 4 } ]
```

`{name}` in the input code fits anything and can be used in the output code. `seconds` is 6 if left out.
