# Interlace in practice

![A folded solid and a mushroom island, drawn as symbols for the two projects](showcase.svg)

GenesisY and Mush-Isle are private applications. Their Interlace implementations stay private. These original symbols introduce two scenarios you can try with [the public example](../examples/threshold.interlace).

## GenesisY

GenesisY is an independent CAD and solid modeling application.

**Show or hide a room label.** Imagine a floor plan with a café. Use `badge(label, enabled)` to turn room names on or off. With labels on, `badge("Café", true)` should return `"Café"` with the accent intact. With labels off, `badge("Café", false)` should return an empty string.

## Mush-Isle

Mush-Isle is a game.

**Collect ten mushrooms.** Imagine a quest that unlocks a reward at ten mushrooms. Use `ready(count, minimum)` to decide when the player qualifies. Nine falls short. Both `ready(10, 10)` and `ready(11, 10)` should return `true`. A single `>` in place of `>=` would make the player collect one extra mushroom.

[Compare the public test cases](../examples/cases.json) · [Run the example](../README.md) · [Find a first contribution](../ROADMAP.md#first-contributions)
