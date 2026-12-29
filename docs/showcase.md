# Interlace in practice

![A dimensioned solid for GenesisY and two mushrooms on a floating island for Mush-Isle](showcase.svg)

We drew these illustrations for two examples you can try with [the public module](../examples/threshold.interlace). The application code and artwork for both projects stay private.

## GenesisY

You’re drawing a floor plan in GenesisY, a CAD and solid modeling app. One room is a café. When you turn the labels off and back on, does the accent survive?

Try `badge("Café", true)`. It should return `"Café"`, accent and all. Switch the flag to `false` and you should get an empty string.

## Mush-Isle

For a quest in a game like Mush-Isle, you might ask the player to collect ten mushrooms. The first three cases in the example check the reward just before, at and just after ten.

Try changing `>=` to `>` in the Rust version of `ready`. Nine still falls short and eleven still earns the reward. Only `ready(10, 10)` gives the wrong answer.

[Compare the public test cases](../examples/cases.json) · [Run the example](../README.md) · [Find a first contribution](../ROADMAP.md#first-contributions)
