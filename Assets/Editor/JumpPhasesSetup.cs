using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// Splits Assets/Assets/Animations/JUMP_FINAl.anim (3.8s, 2 full cycles) into 3 clean sub-clips:
/// - Jump_Takeoff.anim (1.30s -> 1.73s, quick push-off into tucked air pose)
/// - Jump_AirHold.anim (1.72s -> 1.84s ping-pong loop, crouched mid-air hold)
/// - Jump_Land.anim    (1.97s -> 2.47s, leg extension + landing absorb + start recovery)
/// and wires the 3-phase jump state machine into MAIN_CHARACTER_THREE.controller.
/// </summary>
public static class JumpPhasesSetup
{
    private const string SourceClipPath = "Assets/Assets/Animations/JUMP_FINAl.anim";
    private const string TakeoffClipPath = "Assets/Assets/Animations/Jump_Takeoff.anim";
    private const string AirHoldClipPath = "Assets/Assets/Animations/Jump_AirHold.anim";
    private const string LandClipPath = "Assets/Assets/Animations/Jump_Land.anim";
    private const string ControllerPath = "Assets/Assets/MAIN_CHARACTER_THREE.controller";

    [MenuItem("Tools/Gameplay/Setup 3-Phase Jump Animation")]
    public static void Apply()
    {
        try
        {
            AnimationClip src = AssetDatabase.LoadAssetAtPath<AnimationClip>(SourceClipPath);
            if (src == null)
                throw new Exception("Source clip not found: " + SourceClipPath);

            AnimationClip takeoff = CreateTrimmedClip(src, 1.30f, 1.73f, false, false, TakeoffClipPath, "Jump_Takeoff");
            AnimationClip airHold = CreateTrimmedClip(src, 1.72f, 1.84f, true, true, AirHoldClipPath, "Jump_AirHold");
            AnimationClip land = CreateTrimmedClip(src, 1.97f, 2.47f, false, false, LandClipPath, "Jump_Land");

            WireAnimatorController(takeoff, airHold, land);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[JumpPhasesSetup] Successfully created 3 jump sub-clips and updated MAIN_CHARACTER_THREE.controller.");

            if (Application.isBatchMode)
                EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError("[JumpPhasesSetup] Exception: " + ex);
            if (Application.isBatchMode)
                EditorApplication.Exit(1);
            throw;
        }
    }

    private static AnimationClip CreateTrimmedClip(
        AnimationClip source,
        float startTime,
        float endTime,
        bool pingPong,
        bool loopTime,
        string assetPath,
        string clipName)
    {
        float segDur = Mathf.Max(0.02f, endTime - startTime);
        float totalDur = pingPong ? segDur * 2f : segDur;

        AnimationClip clip = new AnimationClip
        {
            name = clipName,
            frameRate = source.frameRate > 0f ? source.frameRate : 30f
        };

        EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(source);
        foreach (var binding in bindings)
        {
            AnimationCurve srcCurve = AnimationUtility.GetEditorCurve(source, binding);
            if (srcCurve == null) continue;

            var keys = new List<Keyframe>();
            float startVal = srcCurve.Evaluate(startTime);
            float endVal = srcCurve.Evaluate(endTime);

            keys.Add(new Keyframe(0f, startVal, 0f, 0f));

            foreach (var k in srcCurve.keys)
            {
                if (k.time > startTime + 0.002f && k.time < endTime - 0.002f)
                {
                    keys.Add(new Keyframe(k.time - startTime, k.value, k.inTangent, k.outTangent));
                }
            }

            keys.Add(new Keyframe(segDur, endVal, 0f, 0f));

            if (pingPong)
            {
                // Mirror back from endTime -> startTime for a completely seamless crouched hold loop
                for (int i = srcCurve.keys.Length - 1; i >= 0; i--)
                {
                    var k = srcCurve.keys[i];
                    if (k.time > startTime + 0.002f && k.time < endTime - 0.002f)
                    {
                        float mirroredT = segDur + (endTime - k.time);
                        keys.Add(new Keyframe(mirroredT, k.value, -k.outTangent, -k.inTangent));
                    }
                }
                keys.Add(new Keyframe(totalDur, startVal, 0f, 0f));
            }

            AnimationCurve dstCurve = new AnimationCurve(keys.ToArray());
            AnimationUtility.SetEditorCurve(clip, binding, dstCurve);
        }

        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(source);
        settings.startTime = 0f;
        settings.stopTime = totalDur;
        settings.loopTime = loopTime;
        AnimationUtility.SetAnimationClipSettings(clip, settings);

        AnimationClip existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(assetPath);
        if (existing != null)
        {
            EditorUtility.CopySerialized(clip, existing);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        AssetDatabase.CreateAsset(clip, assetPath);
        return clip;
    }

    private static void EnsureParameter(AnimatorController controller, string name, AnimatorControllerParameterType type)
    {
        foreach (var p in controller.parameters)
        {
            if (p.name == name)
                return;
        }
        controller.AddParameter(name, type);
    }

    private static void WireAnimatorController(AnimationClip takeoff, AnimationClip airHold, AnimationClip land)
    {
        AnimatorController ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (ctrl == null)
            throw new Exception("AnimatorController not found: " + ControllerPath);

        EnsureParameter(ctrl, "JumpStart", AnimatorControllerParameterType.Trigger);
        EnsureParameter(ctrl, "NearGround", AnimatorControllerParameterType.Bool);
        EnsureParameter(ctrl, "VerticalVelocity", AnimatorControllerParameterType.Float);

        AnimatorStateMachine sm = ctrl.layers[0].stateMachine;

        AnimatorState idleState = null;
        AnimatorState walkState = null;
        AnimatorState sprintState = null;
        var toRemove = new List<AnimatorState>();

        foreach (var cs in sm.states)
        {
            string n = cs.state.name;
            if (n == "Idle") idleState = cs.state;
            else if (n == "Walking") walkState = cs.state;
            else if (n == "Sprinting") sprintState = cs.state;
            else if (n == "Jump" || n == "JumpStart" || n == "JumpAir" || n == "JumpLand")
                toRemove.Add(cs.state);
        }

        if (idleState == null || walkState == null || sprintState == null)
            throw new Exception("Missing Idle/Walking/Sprinting states in MAIN_CHARACTER_THREE.controller");

        // Clean Any State transitions targeting old jump states
        var anyToRemove = new List<AnimatorStateTransition>();
        foreach (var tr in sm.anyStateTransitions)
        {
            if (tr.destinationState == null || toRemove.Contains(tr.destinationState))
                anyToRemove.Add(tr);
        }
        foreach (var tr in anyToRemove)
            sm.RemoveAnyStateTransition(tr);

        // Clean locomotion transitions targeting old jump states
        foreach (var loco in new[] { idleState, walkState, sprintState })
        {
            var rm = new List<AnimatorStateTransition>();
            foreach (var tr in loco.transitions)
            {
                if (tr.destinationState == null || toRemove.Contains(tr.destinationState))
                    rm.Add(tr);
            }
            foreach (var tr in rm)
                loco.RemoveTransition(tr);
        }

        foreach (var st in toRemove)
            sm.RemoveState(st);

        // Create the 3 jump phase states
        AnimatorState jumpStart = sm.AddState("JumpStart", new Vector3(320f, -140f, 0f));
        jumpStart.motion = takeoff;
        jumpStart.speed = 2.15f; // 0.43s / 2.15 = 0.20s snappy takeoff

        AnimatorState jumpAir = sm.AddState("JumpAir", new Vector3(560f, -140f, 0f));
        jumpAir.motion = airHold;
        jumpAir.speed = 0.45f; // Gentle crouched hold loop in mid-air

        AnimatorState jumpLand = sm.AddState("JumpLand", new Vector3(560f, 20f, 0f));
        jumpLand.motion = land;
        jumpLand.speed = 2.10f; // 0.50s / 2.10 = 0.24s crisp landing absorb

        // Allow Any State -> JumpStart to interrupt active locomotion blends immediately (zero delay)
        foreach (var loco in new[] { idleState, walkState, sprintState })
        {
            foreach (var tr in loco.transitions)
            {
                tr.interruptionSource = TransitionInterruptionSource.Source;
            }
        }

        // 1) Any State -> JumpStart on explicit JumpStart trigger (never retriggers itself)
        AnimatorStateTransition anyToJump = sm.AddAnyStateTransition(jumpStart);
        anyToJump.canTransitionToSelf = false;
        anyToJump.hasExitTime = false;
        anyToJump.hasFixedDuration = true;
        anyToJump.duration = 0.03f;
        anyToJump.offset = 0f;
        anyToJump.AddCondition(AnimatorConditionMode.If, 0f, "JumpStart");

        // 2) Locomotion -> JumpAir on genuine unintended fall (IsGrounded == false after coyote + ground probe)
        foreach (var loco in new[] { idleState, walkState, sprintState })
        {
            var fallTr = loco.AddTransition(jumpAir);
            fallTr.hasExitTime = false;
            fallTr.hasFixedDuration = true;
            fallTr.duration = 0.10f;
            fallTr.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsGrounded");
        }

        // 3) JumpStart -> JumpAir (auto after takeoff finishes)
        var startToAir = jumpStart.AddTransition(jumpAir);
        startToAir.hasExitTime = true;
        startToAir.exitTime = 0.85f;
        startToAir.hasFixedDuration = true;
        startToAir.duration = 0.08f;

        // 4) JumpStart -> JumpLand (short hop)
        var startToLand = jumpStart.AddTransition(jumpLand);
        startToLand.hasExitTime = false;
        startToLand.hasFixedDuration = true;
        startToLand.duration = 0.05f;
        startToLand.AddCondition(AnimatorConditionMode.If, 0f, "NearGround");
        startToLand.AddCondition(AnimatorConditionMode.Less, -1.0f, "VerticalVelocity");

        // 5) JumpStart safety fallback to locomotion if grounded early
        AddGroundedLocomotionExits(jumpStart, idleState, walkState, sprintState, false, 0f, 0f, 0f, 0.08f);

        // 6) JumpAir -> JumpLand when predictive ground probe detects floor nearby
        var airToLandNear = jumpAir.AddTransition(jumpLand);
        airToLandNear.hasExitTime = false;
        airToLandNear.hasFixedDuration = true;
        airToLandNear.duration = 0.06f;
        airToLandNear.AddCondition(AnimatorConditionMode.If, 0f, "NearGround");

        // 7) JumpAir -> JumpLand fallback on immediate ground contact
        var airToLandGnd = jumpAir.AddTransition(jumpLand);
        airToLandGnd.hasExitTime = false;
        airToLandGnd.hasFixedDuration = true;
        airToLandGnd.duration = 0.05f;
        airToLandGnd.AddCondition(AnimatorConditionMode.If, 0f, "IsGrounded");

        // 8) JumpLand -> Locomotion (quick exit straight into sprint/walk when moving, full absorb into Idle)
        AddGroundedLocomotionExits(jumpLand, idleState, walkState, sprintState, true, 0.82f, 0.45f, 0.42f, 0.10f);

        // 9) JumpLand -> JumpAir if falling off a ledge during landing
        var landToAir = jumpLand.AddTransition(jumpAir);
        landToAir.hasExitTime = false;
        landToAir.hasFixedDuration = true;
        landToAir.duration = 0.08f;
        landToAir.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsGrounded");
        landToAir.AddCondition(AnimatorConditionMode.IfNot, 0f, "NearGround");

        EditorUtility.SetDirty(ctrl);
    }

    private static void AddGroundedLocomotionExits(
        AnimatorState fromState,
        AnimatorState idle,
        AnimatorState walk,
        AnimatorState sprint,
        bool hasExitTime,
        float idleExitTime,
        float walkExitTime,
        float sprintExitTime,
        float duration)
    {
        var toSprint = fromState.AddTransition(sprint);
        toSprint.hasExitTime = hasExitTime;
        toSprint.exitTime = sprintExitTime;
        toSprint.hasFixedDuration = true;
        toSprint.interruptionSource = TransitionInterruptionSource.Source;
        toSprint.duration = duration;
        toSprint.AddCondition(AnimatorConditionMode.If, 0f, "IsGrounded");
        toSprint.AddCondition(AnimatorConditionMode.Greater, 0.78f, "Speed");

        var toWalk = fromState.AddTransition(walk);
        toWalk.hasExitTime = hasExitTime;
        toWalk.exitTime = walkExitTime;
        toWalk.hasFixedDuration = true;
        toWalk.interruptionSource = TransitionInterruptionSource.Source;
        toWalk.duration = duration;
        toWalk.AddCondition(AnimatorConditionMode.If, 0f, "IsGrounded");
        toWalk.AddCondition(AnimatorConditionMode.Greater, 0.08f, "Speed");
        toWalk.AddCondition(AnimatorConditionMode.Less, 0.79f, "Speed");

        var toIdle = fromState.AddTransition(idle);
        toIdle.hasExitTime = hasExitTime;
        toIdle.exitTime = idleExitTime;
        toIdle.hasFixedDuration = true;
        toIdle.interruptionSource = TransitionInterruptionSource.Source;
        toIdle.duration = duration + 0.02f;
        toIdle.AddCondition(AnimatorConditionMode.If, 0f, "IsGrounded");
        toIdle.AddCondition(AnimatorConditionMode.Less, 0.09f, "Speed");
    }
}
