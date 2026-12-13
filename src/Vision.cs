// Written by @auRose94 (https://github.com/auRose94) under MIT license. See LICENSE.txt in this repo for details.
// Background vision caption thread and frame dumps; vision steering hints fed to the action model.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Photon.Pun;
using Photon.Realtime;

namespace KKLLMNPC
{
    internal partial class NPCInstance
    {
        // Vision circuit breaker: N consecutive empty captions means the "vision"
        // model can't see (a text finetune behind a vision-shaped endpoint — the
        // 2026-11-17 gemma playtest burned a ~30s serial-LLM slot every
        // ImageEveryNTicks for a whole session on exactly this). The worker hands
        // the trip to the main thread via a flag (Unity time is main-thread-only);
        // the cooldown gate below reads it.
        private const int VisionBreakerStreak = 3;
        private const float VisionBreakerCooldownSec = 600f;
        private int _visionEmptyStreak;
        private volatile bool _visionBreakerTrip;
        private float _visionCooldownUntil;

        // Launch the caption pass when due (every N ticks) and not currently running;
        // wedge-reset if a hung HTTP call left visionBusy stuck past 2 minutes.
        private void MaybeStartVisionPass()
        {
            if (!_cfgVision.Value || !MainReady) return;
            if (_visionBreakerTrip)
            {
                _visionBreakerTrip = false;
                _visionCooldownUntil = Time.unscaledTime + VisionBreakerCooldownSec;
            }
            if (Time.unscaledTime < _visionCooldownUntil) return;
            if (_visionBusy)
            {
                // Reset a wedged vision flag (hung HTTP, etc.) after 2 minutes.
                if (Time.unscaledTime - _visionStartTime > VisionHungTimeout) _visionBusy = false; else return;
            }
            if (_tick - _lastVisionTick < Math.Max(1, _cfgVisionEvery.Value)) return;
            if (!IsAlive(_kobold) || !IsAlive(_cam)) return;
            _visionBusy = true;
            _visionStartTime = Time.unscaledTime;
            _lastVisionTick = _tick;
            // Use Task.Run (thread pool) instead of new Thread to avoid thread
            // exhaustion under heavy load (multiple NPCs, vision on, commentary on).
            System.Threading.Tasks.Task.Run(() => VisionWorker());
        }

        // Background caption worker: render on main thread, caption on its own
        // thread so the decision loop never blocks on vision encode. Stores scene and the
        // last frame so the action model can reuse the image without re-rendering.
        private void VisionWorker()
        {
            try
            {
                // Render the current first-person view on the main thread.
                byte[] jpg = null;
                try { jpg = (byte[])RunOnMainThread(() => (object)CaptureImageBytes(), 8000); }
                catch (Exception) { return; }
                if (jpg == null || jpg.Length == 0) { Logger.LogWarning("vision: no frame captured"); return; }
                _lastVisionB64 = "data:image/jpeg;base64," + Convert.ToBase64String(jpg);

                string img = _lastVisionB64;

                if (_cfgVisionDebug.Value) DumpVisionFrame(jpg);

                Logger.LogInfo($"vision: sending {jpg.Length / 1024}KB frame (yaw={F(_yawDeg)})");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                string cap = CaptionImage(img);
                sw.Stop();

                if (!string.IsNullOrEmpty(cap))
                {
                    _visionEmptyStreak = 0;
                    if (!_visionModelLoggedOnce)
                    {
                        _visionModelLoggedOnce = true;
                        string m = !string.IsNullOrWhiteSpace(_cfgVisModel.Value) ? _cfgVisModel.Value : _cfgModel.Value;
                        Logger.LogInfo("KKLLMNPC: vision captions via model=" + m);
                    }
                    _lastVisionCaption = cap; // remembered for next pass's context

                    // Auto-remember landmarks it mentions ("bed is left", "toilet at
                    // 2m ahead") so the action model accumulates a spatial map.
                    try
                    {
                        foreach (var line in cap.Split(new[] { '.', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            string l = line.Trim();
                            if (l.Length < 4 || l.Length > 60) continue;
                            string low = l.ToLowerInvariant();
                            // "X is <dir>" / "X at <dist>m <dir>" / "X left|right|ahead"
                            if (low.Contains(" is ") || low.Contains(" at ") || low.Contains(" ahead") || low.Contains(" left") || low.Contains(" right") || low.Contains(" behind"))
                                RememberFact(l);
                        }
                    }
                    catch (Exception e) { Logger.LogDebug($"vision fact remember: {e.Message}"); }

                    // Parse steering hint "go:<deg>:<reason>" out of the caption.
                    _visionSteer = null;
                    int gi = cap.IndexOf("go:", StringComparison.OrdinalIgnoreCase);
                    if (gi >= 0)
                    {
                        string rest = cap.Substring(gi + 3);
                        int end = rest.IndexOfAny(new[] { ':', '|', ' ', '\n' });
                        if (end < 0) end = rest.Length;
                        float deg;
                        if (float.TryParse(rest.Substring(0, end), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out deg))
                        {
                            deg = Mathf.Clamp(deg, -120f, 120f);
                            string why = rest.Length > end + 1 ? rest.Substring(end + 1).Trim(':', ' ', '|', '\n') : "vision";
                            _visionSteer = new VisionSteer { deg = deg, reason = why.Length > 0 ? why : "vision" };
                        }
                    }
                    // Also keep the text part (without the go:" token) as the caption.
                    int cut = cap.IndexOf("| go:", StringComparison.OrdinalIgnoreCase);
                    string desc = gi >= 0 ? (cut >= 0 ? cap.Substring(0, cut).Trim() : cap.Substring(0, gi).Trim()) : cap;
                    _sceneDesc = string.IsNullOrEmpty(desc) ? cap : desc;
                    Logger.LogInfo($"vision ({sw.ElapsedMilliseconds}ms): " + cap);
                }
                else
                {
                    _visionEmptyStreak++;
                    if (_visionEmptyStreak >= VisionBreakerStreak)
                    {
                        _visionEmptyStreak = 0;
                        _visionBreakerTrip = true; // main thread starts the cooldown
                        // Tell the AGENT too — otherwise it keeps "checking the
                        // screenshot" it never gets and plans around phantom vision.
                        _lastVisionB64 = null;
                        _sceneDesc = "(your eyes are offline — the vision model returns nothing; plan from sonar, radar and ls, not screenshots)";
                        Logger.LogWarning($"vision: {VisionBreakerStreak} empty captions in a row — pausing vision for "
                            + (int)(VisionBreakerCooldownSec / 60) + " minutes (vision model not answering?)");
                    }
                    else Logger.LogWarning($"vision: empty caption after {sw.ElapsedMilliseconds}ms (model may not be vision-capable)");
                }
            }
            catch (Exception e) { Logger.LogWarning("vision: " + e.Message); }
            finally { _visionBusy = false; }
        }

        // Write the exact JPEG the VLM sees so you can inspect the NPC's view.
        // Write the exact image the vision model saw to BepInEx/plugins/KKLLMNPC_frames/
        // and keep only the last 40, so you can inspect what it's reacting to.
        private void DumpVisionFrame(byte[] jpg)
        {
            if (jpg == null || jpg.Length == 0) return;
            try
            {
                string dir = Path.Combine(Path.GetDirectoryName(Plugin.Config.ConfigFilePath) ?? "", "..", "plugins", "KKLLMNPC_frames");
                dir = Path.GetFullPath(dir);
                try { Directory.CreateDirectory(dir); } catch (Exception) { return; }
                int idx = ++_visionShot;
                string path = Path.Combine(dir, $"v{idx:D4}_{(int)_yawDeg}.jpg");
                File.WriteAllBytes(path, jpg);
                // Keep only the last 40 frames.
                try
                {
                    var files = new DirectoryInfo(dir).GetFiles("v*.jpg").OrderBy(f => f.Name).ToList();
                    while (files.Count > 40) { try { files[0].Delete(); } catch (Exception e) { Logger.LogDebug($"vision frame cleanup: {e.Message}"); } files.RemoveAt(0); }
                }
                catch (Exception e) { Logger.LogDebug($"vision frame cleanup: {e.Message}"); }
            }
            catch (Exception e) { Logger.LogWarning("vision dump: " + e.Message); }
        }

        // The vision caption's static text. Provenance via PromptSource.Choose
        // (mirrors the act-loop system prompt): 1) a genuinely-customized
        // [Vision] Prompt config (an inline value equal to the file/embedded
        // copy is the auto-written legacy default and is ignored), 2) the
        // [Vision] PromptFile chat template ({stereo} expands to the stereo
        // clause below), 3) the DLL's embedded copy. Only the STATIC text
        // lives in the file — goal/blocked/Previously are appended per call in
        // CaptionImage.
        private string VisionPromptBase()
        {
            string inline = null;
            try { inline = _cfgVisionPrompt != null ? _cfgVisionPrompt.Value : null; } catch (Exception) { }
            string file = null;
            try
            {
                string path = _cfgVisionPromptFile != null ? (_cfgVisionPromptFile.Value ?? "").Trim() : "";
                if (path.Length > 0) file = TryReadPromptFile(path);
            }
            catch (Exception) { }

            // If grounded prompt is enabled and no custom prompt is set, use the improved grounded prompt
            bool useGrounded = _cfgVisionGrounded != null && _cfgVisionGrounded.Value;
            string embeddedFallback = useGrounded ? "system_prompt_vision_improved.txt" : "system_prompt_vision.txt";

            string chosen = PromptSource.Choose(inline, file, PromptSource.Embedded(embeddedFallback));
            var vars = new Dictionary<string, string>
            {
                ["{stereo}"] = StereoClause(),
                ["{known_objects}"] = BuildVisionGrounding(),
                ["{key_places}"] = BuildKeyPlacesSummary(),
            };
            return TextUtil.ExpandTemplate(chosen, vars);
        }

        // Build grounding context for the vision prompt: known nearby objects.
        // This gives the vision model a list of expected objects to look for, reducing hallucination.
        private string BuildVisionGrounding()
        {
            var sb = new StringBuilder();
            try
            {
                var nearby = DescribeNearby();
                if (nearby != null && nearby.Count > 0)
                {
                    sb.AppendLine("Nearby objects:");
                    foreach (var obj in nearby)
                    {
                        var dict = obj as Dictionary<string, object>;
                        if (dict == null) continue;
                        string name = dict.ContainsKey("n") ? dict["n"]?.ToString() : null;
                        string kind = dict.ContainsKey("i") ? dict["i"]?.ToString() : null;
                        if (!string.IsNullOrEmpty(name))
                        {
                            sb.Append("- ");
                            if (!string.IsNullOrEmpty(kind)) sb.Append(kind + ": ");
                            sb.AppendLine(name);
                        }
                    }
                }
                else
                {
                    sb.AppendLine("Nearby objects: (none detected)");
                }
            }
            catch (Exception)
            {
                sb.AppendLine("Nearby objects: (error retrieving)");
            }
            return sb.ToString();
        }

        // Build a summary of key places (map-wide landmarks) for vision grounding.
        private string BuildKeyPlacesSummary()
        {
            var sb = new StringBuilder();
            try
            {
                var places = KeyPlacesList();
                if (places != null && places.Count > 0)
                {
                    sb.AppendLine("Key places (map-wide):");
                    foreach (var place in places)
                    {
                        var dict = place as Dictionary<string, object>;
                        if (dict == null) continue;
                        string name = dict.ContainsKey("n") ? dict["n"]?.ToString() : null;
                        string kind = dict.ContainsKey("i") ? dict["i"]?.ToString() : null;
                        if (!string.IsNullOrEmpty(name))
                        {
                            sb.Append("- ");
                            if (!string.IsNullOrEmpty(kind)) sb.Append(kind + ": ");
                            sb.AppendLine(name);
                        }
                    }
                }
                else
                {
                    sb.AppendLine("Key places: (none known)");
                }
            }
            catch (Exception)
            {
                sb.AppendLine("Key places: (error retrieving)");
            }
            return sb.ToString();
        }

        // The stereo-vision sentence, built dynamically (the Config default bakes
        // it in at STARTUP only — a dynamic build follows Enabled/StereoIPD live).
        private string StereoClause()
        {
            if (_cfgVision == null || !_cfgVision.Value) return "";
            return "You may have stereo vision (left+right) or a single image. If stereo, you may describe depth and relative positions. Eye separation is " +
                (_cfgStereoIPD != null ? _cfgStereoIPD.Value.ToString() : "0.063") + " meters. ";
        }

        // Send the JPEG to the vision model for a short scene caption. Uses the
        // [VisionModel] config when set; otherwise falls back to the main LLM
        // endpoint (which must then be a vision-capable model).
        // Call a (possibly separate, vision-capable) model with the JPEG + the caption
        // prompt + current goal + the previous caption (as 'Previously') — so it describes
        // what's new instead of repeating it.
        private string CaptionImage(string imageB64)
        {
            try
            {
                string model = !string.IsNullOrWhiteSpace(_cfgVisModel.Value) ? _cfgVisModel.Value.Trim() : EffectiveModel();
                string endpoint = !string.IsNullOrWhiteSpace(_cfgVisEndpoint.Value) ? _cfgVisEndpoint.Value.Trim() : Endpoint();
                string apiKey = !string.IsNullOrWhiteSpace(_cfgVisApiKey.Value) ? _cfgVisApiKey.Value : Val(_cfgApiKey);

                // Give the vision model its own prior caption as context so it can
                // tell *what changed* instead of describing from zero every time.
                // Also give it the NPC's current goal so its steering suggestion is
                // goal-driven, not just "most open space".
                string visionText = VisionPromptBase() +
                    " Current goal: \"" + _lastThought + "\"" +
                    (_blockedInfo != null ? " Note: " + _blockedInfo + "." : "");
                if (!string.IsNullOrEmpty(_lastVisionCaption))
                    visionText += " Previously: \"" + _lastVisionCaption + "\".";

                var payload = new Dictionary<string, object>
                {
                    ["model"] = model,
                    ["messages"] = new object[]
                    {
                        new Dictionary<string, object>
                        {
                            ["role"] = "user",
                            ["content"] = new object[]
                            {
                                new Dictionary<string, object> { ["type"] = "text", ["text"] = visionText },
                                new Dictionary<string, object> { ["type"] = "image_url", ["image_url"] = new Dictionary<string, object> { ["url"] = imageB64 } },
                            },
                        },
                    },
                    ["max_tokens"] = _cfgVisMaxTokens.Value,
                    // Was hardcoded 0.2; now a config knob ([VisionModel] Temperature)
                    // — spatial reasoners like ZDTaichu want 0 for grounding work.
                    ["temperature"] = (double)(_cfgVisTemperature != null ? _cfgVisTemperature.Value : 0.2f),
                    ["stream"] = false,
                };
                ApplyThinkingParams(payload);
                string body = Json.Write(payload);

                // 2 attempts but 60s each, so the worst case (60 + 1s backoff + 60)
                // stays inside the 120s envelope the single-attempt version had. The
                // vision worker is gated by _visionBusy, so a 4-minute stall here
                // would leave steering permanently stale.
                var visSw = System.Diagnostics.Stopwatch.StartNew();
                string json = SafeHttp.Post(endpoint, body, apiKey,
                    retries: 2, timeout: TimeSpan.FromSeconds(60), maxResponseBytes: 1024 * 1024,
                    onError: e => Logger.LogWarning("Vision endpoint: " + e));
                try { RecordVisionTurn(payload, json, visSw.ElapsedMilliseconds); } catch (Exception) { }
                if (json == null) return null;
                {
                    var root = Json.Parse(json) as Dictionary<string, object>;
                    var choices = root?.GetValueOrDefault("choices") as List<object>;
                    if (choices == null || choices.Count == 0) return null;
                    var msg = (choices[0] as Dictionary<string, object>)?.GetValueOrDefault("message") as Dictionary<string, object>;
                    string content = msg?.GetValueOrDefault("content") as string;
                    return string.IsNullOrWhiteSpace(content) ? null : content.Trim();
                }
            }
            catch (Exception e) { Logger.LogWarning("vision endpoint: " + e.Message); return null; }
        }

        // Vision round-trips post directly (not through PostChatPayload), so they
        // record themselves — same file contract as RecordTurn. RecordableMessages
        // strips the image parts to {"omit":"binary"}; the raw frames live in the
        // separate [Vision] DebugDumpFrames folder if a training pass needs them.
        private void RecordVisionTurn(Dictionary<string, object> payload, string rawResponse, long ms)
        {
            if (!DataRecord.Enabled) return;
            object modelBoxed;
            var rec = new Dictionary<string, object>
            {
                ["mode"] = "vision",
                ["npc"] = MyName(),
                ["ms"] = ms,
                ["ok"] = rawResponse != null ? 1 : 0,
            };
            rec["model"] = payload.TryGetValue("model", out modelBoxed) && modelBoxed != null ? modelBoxed.ToString() : "";
            object msgsBoxed;
            payload.TryGetValue("messages", out msgsBoxed);
            rec["msgs"] = DataRecord.RecordableMessages(msgsBoxed);
            if (rawResponse != null)
            {
                string content = ExtractRespContent(rawResponse);
                var resp = new Dictionary<string, object>();
                if (content != null) resp["content"] = content;
                else resp["raw"] = rawResponse.Length > 4096 ? rawResponse.Substring(0, 4096) : rawResponse;
                rec["resp"] = resp;
            }
            DataRecord.Turn(rec);
        }
    }
}
