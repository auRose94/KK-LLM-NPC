# Grounded Vision Prompt (Experimental)

## Overview

The grounded vision prompt is an experimental feature that reduces hallucination in vision models by providing them with context about what objects are actually nearby in the game world.

## Problem

Vision-capable models (like Qwen-VL) can sometimes "hallucinate" — they describe objects that aren't actually in the scene. This is especially problematic for game NPCs that need accurate spatial awareness.

## Solution

The grounded vision prompt:
1. **Injects known objects** — Lists objects detected by the game's physics system (within 14m radius)
2. **Provides key places** — Lists map-wide landmarks (nests, beds, farm plots, etc.)
3. **Requests structured output** — Asks for JSON instead of free-form text
4. **Sets anti-hallucination rules** — Tells the model to only report what it can clearly see

## How to Enable

Add to your `BepInEx/config/kkllmnpc.cfg`:

```ini
[Vision]
GroundedPrompt = true
```

Then set a vision-capable model:

```ini
[VisionModel]
Model = qwen-vl  # or another vision-capable model
Endpoint = http://localhost:1234/v1/chat/completions  # or your vision endpoint
```

## How It Works

When `GroundedPrompt = true`, the mod:

1. Uses `system_prompt_vision_improved.txt` instead of `system_prompt_vision.txt`
2. Expands `{known_objects}` with a list of nearby objects from `DescribeNearby()`
3. Expands `{key_places}` with map-wide landmarks from `KeyPlacesList()`
4. Requests structured JSON output with fields:
   - `visible_known`: objects from the known list that are visible
   - `visible_unknown`: objects NOT in the known list (only if confident)
   - `layout`: spatial description (ahead/left/right/behind)
   - `hazards`: drops or blockers
   - `nav_advice`: navigation suggestion

## Example Output

```json
{
  "visible_known": ["play station", "bed", "watering can"],
  "visible_unknown": [],
  "layout": "play station to the left, bed ahead, watering can to the right",
  "hazards": "none",
  "nav_advice": "go:-45:play station"
}
```

## Customization

You can customize the grounded prompt by editing:
- `system_prompt_vision_improved.txt` — the prompt template
- Or create your own and set `[Vision] PromptFile = your_prompt.txt`

The prompt supports these placeholders:
- `{stereo}` — expands to stereo vision description (if enabled)
- `{known_objects}` — expands to nearby objects list
- `{key_places}` — expands to key places list

## Testing

To test the grounded vision prompt:

1. Enable it in config: `[Vision] GroundedPrompt = true`
2. Set a vision-capable model: `[VisionModel] Model = <your-vision-model>`
3. Enable vision debugging: `[Vision] DebugDumpFrames = true`
4. Check the logs: `BepInEx/plugins/LogOutput.log`
5. Inspect the frames: `BepInEx/plugins/KKLLMNPC_frames/`

## Limitations

- **Experimental** — This is a new feature and may not work well with all vision models
- **Token usage** — The grounding context adds tokens to the prompt (typically 100-300 tokens)
- **Performance** — The grounding context is built on every vision pass (negligible overhead)

## Future Work

Potential improvements:
- **Validation** — Check if the vision model's output matches known objects
- **Confidence scoring** — Ask the model to rate confidence for each detected object
- **Temporal grounding** — Use previous captions to maintain consistency
- **Object tracking** — Track objects across multiple frames

## Troubleshooting

**Problem:** Vision model still hallucinates with grounded prompt
- **Solution:** Try a different vision model (Qwen-VL, LLaVA, etc.)
- **Solution:** Reduce temperature: `[VisionModel] Temperature = 0.0`
- **Solution:** Increase max tokens: `[VisionModel] MaxTokens = 150`

**Problem:** Vision model doesn't use the known objects list
- **Solution:** Check that `[Vision] Enabled = true`
- **Solution:** Verify the grounding context is being injected (check logs)
- **Solution:** Try a model with better instruction-following capabilities

**Problem:** High token usage
- **Solution:** Reduce `[Vision] EveryNTicks` to run vision less frequently
- **Solution:** Disable vision when not needed: `[Vision] Enabled = false`