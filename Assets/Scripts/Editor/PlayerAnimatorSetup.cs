using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class PlayerAnimatorSetup
{
    private const string ControllerFolder = "Assets/Animations/Animator Controller";
    private const string ControllerPath = "Assets/Animations/Animator Controller/PlayerAnimator.controller";
    private const string CharacterFbxPath = "Assets/Characters/Aj.fbx";
    private const string LegacyIdleFbxPath = "Assets/Animations/Aj@Idle.fbx";

    private struct ClipSpec
    {
        public string StateName;
        public string FbxPath;
        public bool Loop;
        public Vector3 NodePos;

        public ClipSpec(string stateName, string fbxPath, bool loop, Vector3 nodePos)
        {
            StateName = stateName;
            FbxPath = fbxPath;
            Loop = loop;
            NodePos = nodePos;
        }
    }

    private static readonly ClipSpec[] AnimationSpecs =
    {
        new ClipSpec("Idle",   "Assets/Animations/Aj@Breathing Idle.fbx", true,  new Vector3(300, 100, 0)),
        new ClipSpec("Walk",   "Assets/Animations/Aj@Walking.fbx",        true,  new Vector3(580,  40, 0)),
        new ClipSpec("Run",    "Assets/Animations/Aj@Standard Run.fbx",   true,  new Vector3(580, 160, 0)),
        new ClipSpec("Jump",   "Assets/Animations/Aj@Jump.fbx",           false, new Vector3(300, -40, 0)),
        new ClipSpec("Crouch", "Assets/Animations/Aj@Crouching Idle.fbx", true,  new Vector3(300, 260, 0)),
        new ClipSpec("Wave",   "Assets/Animations/Aj@Waving.fbx",         true,  new Vector3(40,  100, 0)),
        new ClipSpec("Turn",   "Assets/Animations/Aj@Left Turn.fbx",      false, new Vector3(40,  220, 0)),
    };

    static PlayerAnimatorSetup()
    {
        EditorApplication.delayCall += () => EnsureSetup(false);
    }

    [MenuItem("Tools/Setup Player Animator Controller")]
    public static void RunSetupManual()
    {
        EnsureSetup(true);
    }

    [MenuItem("Tools/Verify Player Animations")]
    public static void RunVerification()
    {
        EnsureSetup(true);
        VerifyAllAnimations();
    }

    public static void EnsureSetup(bool force)
    {
        // 1. Ensure directories exist
        if (!AssetDatabase.IsValidFolder("Assets/Animations"))
            AssetDatabase.CreateFolder("Assets", "Animations");
        if (!AssetDatabase.IsValidFolder(ControllerFolder))
            AssetDatabase.CreateFolder("Assets/Animations", "Animator Controller");

        // 2. Load existing compatible Avatar from Aj.fbx
        Avatar ajAvatar = LoadCharacterAvatar();
        if (ajAvatar == null)
        {
            Debug.LogError($"[PlayerAnimatorSetup] Could not load Avatar from '{CharacterFbxPath}'.");
            return;
        }

        // 3. Configure Humanoid Rig + CopyFromOther(ajAvatar) + Loop/Bake settings on all FBXs
        EnsureFbxRigAndClip(LegacyIdleFbxPath, ajAvatar, true);
        var loadedClips = new Dictionary<string, AnimationClip>();
        foreach (var spec in AnimationSpecs)
        {
            if (!File.Exists(spec.FbxPath))
            {
                Debug.LogWarning($"[PlayerAnimatorSetup] Missing animation FBX: '{spec.FbxPath}'");
                continue;
            }

            EnsureFbxRigAndClip(spec.FbxPath, ajAvatar, spec.Loop);
            AnimationClip clip = LoadAnimationClip(spec.FbxPath);
            if (clip != null)
            {
                loadedClips[spec.StateName] = clip;
            }
            else
            {
                Debug.LogWarning($"[PlayerAnimatorSetup] No AnimationClip found in '{spec.FbxPath}'");
            }
        }

        // 4. Load or create AnimatorController
        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null)
        {
            controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            Debug.Log($"[PlayerAnimatorSetup] Created Animator Controller at '{ControllerPath}'");
        }

        // 5. Ensure Parameters exist
        EnsureParameter(controller, "Speed", AnimatorControllerParameterType.Float);
        EnsureParameter(controller, "IsJumping", AnimatorControllerParameterType.Bool);
        EnsureParameter(controller, "IsCrouching", AnimatorControllerParameterType.Bool);
        EnsureParameter(controller, "IsWaving", AnimatorControllerParameterType.Bool);
        EnsureParameter(controller, "IsTurning", AnimatorControllerParameterType.Bool);

        if (controller.layers.Length == 0)
            controller.AddLayer("Base Layer");

        AnimatorStateMachine rootStateMachine = controller.layers[0].stateMachine;

        // 6. Create or update all states
        var states = new Dictionary<string, AnimatorState>();
        foreach (var childState in rootStateMachine.states)
        {
            states[childState.state.name] = childState.state;
        }

        foreach (var spec in AnimationSpecs)
        {
            if (!states.TryGetValue(spec.StateName, out AnimatorState state))
            {
                state = rootStateMachine.AddState(spec.StateName, spec.NodePos);
                states[spec.StateName] = state;
            }

            if (loadedClips.TryGetValue(spec.StateName, out AnimationClip clip))
            {
                state.motion = clip;
                state.speed = 1f;
            }
        }

        AnimatorState idleState = states["Idle"];
        AnimatorState walkState = states["Walk"];
        AnimatorState runState = states["Run"];
        AnimatorState jumpState = states["Jump"];
        AnimatorState crouchState = states["Crouch"];
        AnimatorState waveState = states["Wave"];
        AnimatorState turnState = states["Turn"];

        rootStateMachine.defaultState = idleState;

        // 7. Configure Transitions
        // Idle <-> Walk
        SetTransition(idleState, walkState, 0.15f,
            new AnimatorCondition { mode = AnimatorConditionMode.Greater, threshold = 0.1f, parameter = "Speed" });
        SetTransition(walkState, idleState, 0.15f,
            new AnimatorCondition { mode = AnimatorConditionMode.Less, threshold = 0.1f, parameter = "Speed" });

        // Walk <-> Run
        SetTransition(walkState, runState, 0.15f,
            new AnimatorCondition { mode = AnimatorConditionMode.Greater, threshold = 0.6f, parameter = "Speed" });
        SetTransition(runState, walkState, 0.15f,
            new AnimatorCondition { mode = AnimatorConditionMode.Less, threshold = 0.6f, parameter = "Speed" });

        // Idle <-> Run (for fast acceleration / deceleration)
        SetTransition(idleState, runState, 0.15f,
            new AnimatorCondition { mode = AnimatorConditionMode.Greater, threshold = 0.6f, parameter = "Speed" });
        SetTransition(runState, idleState, 0.15f,
            new AnimatorCondition { mode = AnimatorConditionMode.Less, threshold = 0.1f, parameter = "Speed" });

        // AnyState -> Jump -> Idle
        SetAnyStateTransition(rootStateMachine, jumpState, 0.10f,
            new AnimatorCondition { mode = AnimatorConditionMode.If, threshold = 0f, parameter = "IsJumping" });
        SetTransition(jumpState, idleState, 0.15f,
            new AnimatorCondition { mode = AnimatorConditionMode.IfNot, threshold = 0f, parameter = "IsJumping" });

        // Locomotion <-> Crouch
        SetTransition(idleState, crouchState, 0.15f,
            new AnimatorCondition { mode = AnimatorConditionMode.If, threshold = 0f, parameter = "IsCrouching" });
        SetTransition(walkState, crouchState, 0.15f,
            new AnimatorCondition { mode = AnimatorConditionMode.If, threshold = 0f, parameter = "IsCrouching" });
        SetTransition(runState, crouchState, 0.15f,
            new AnimatorCondition { mode = AnimatorConditionMode.If, threshold = 0f, parameter = "IsCrouching" });
        SetTransition(crouchState, idleState, 0.15f,
            new AnimatorCondition { mode = AnimatorConditionMode.IfNot, threshold = 0f, parameter = "IsCrouching" });

        // Idle <-> Wave
        SetTransition(idleState, waveState, 0.15f,
            new AnimatorCondition { mode = AnimatorConditionMode.If, threshold = 0f, parameter = "IsWaving" });
        SetTransition(waveState, idleState, 0.15f,
            new AnimatorCondition { mode = AnimatorConditionMode.IfNot, threshold = 0f, parameter = "IsWaving" });

        // Idle <-> Turn
        SetTransition(idleState, turnState, 0.12f,
            new AnimatorCondition { mode = AnimatorConditionMode.If, threshold = 0f, parameter = "IsTurning" });
        SetTransition(turnState, idleState, 0.15f,
            new AnimatorCondition { mode = AnimatorConditionMode.IfNot, threshold = 0f, parameter = "IsTurning" });

        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();

        // 8. Assign to Character in Scene and ensure keepIdleAnimation is false
        AssignToSceneCharacter(controller, ajAvatar);

        Debug.Log("[PlayerAnimatorSetup] PlayerAnimator controller configuration complete with 7 Mixamo clips.");
    }

    public static void VerifyAllAnimations()
    {
        Avatar ajAvatar = LoadCharacterAvatar();
        Debug.Log($"[VerifyAnimations] AjAvatar valid={ajAvatar != null && ajAvatar.isValid}, human={ajAvatar != null && ajAvatar.isHuman}");

        GameObject player = GameObject.Find("PlayerCharacter");
        int passed = 0;
        int failed = 0;

        foreach (var spec in AnimationSpecs)
        {
            ModelImporter importer = AssetImporter.GetAtPath(spec.FbxPath) as ModelImporter;
            AnimationClip clip = LoadAnimationClip(spec.FbxPath);

            if (importer == null || clip == null)
            {
                Debug.LogError($"[VerifyAnimations] FAIL {spec.StateName}: Missing importer or clip at '{spec.FbxPath}'");
                failed++;
                continue;
            }

            bool rigOk = importer.animationType == ModelImporterAnimationType.Human &&
                         importer.avatarSetup == ModelImporterAvatarSetup.CopyFromOther &&
                         importer.sourceAvatar == ajAvatar;
            bool clipOk = clip.isHumanMotion && !clip.empty && clip.length > 0.05f;

            if (player != null && clipOk)
            {
                clip.SampleAnimation(player, 0f);
                clip.SampleAnimation(player, clip.length * 0.5f);
            }

            if (rigOk && clipOk)
            {
                passed++;
                Debug.Log($"[VerifyAnimations] PASS {spec.StateName} ({clip.name}): len={clip.length:F2}s, fps={clip.frameRate}, loop={clip.isLooping}, humanMotion={clip.isHumanMotion}, sourceAvatar={importer.sourceAvatar.name}");
            }
            else
            {
                failed++;
                Debug.LogError($"[VerifyAnimations] FAIL {spec.StateName}: rigOk={rigOk}, clipOk={clipOk}, humanMotion={clip.isHumanMotion}");
            }
        }

        Debug.Log($"[VerifyAnimations] Summary: {passed} passed, {failed} failed out of {AnimationSpecs.Length}.");
    }

    private static Avatar LoadCharacterAvatar()
    {
        Object[] assets = AssetDatabase.LoadAllAssetsAtPath(CharacterFbxPath);
        if (assets == null) return null;
        foreach (var asset in assets)
        {
            if (asset is Avatar avatar)
            {
                return avatar;
            }
        }
        return null;
    }

    private static void EnsureFbxRigAndClip(string fbxPath, Avatar sourceAvatar, bool shouldLoop)
    {
        ModelImporter importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
        if (importer == null) return;

        bool changed = false;

        if (importer.animationType != ModelImporterAnimationType.Human)
        {
            importer.animationType = ModelImporterAnimationType.Human;
            changed = true;
        }

        if (importer.avatarSetup != ModelImporterAvatarSetup.CopyFromOther)
        {
            importer.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
            changed = true;
        }

        if (importer.sourceAvatar != sourceAvatar)
        {
            importer.sourceAvatar = sourceAvatar;
            changed = true;
        }

        ModelImporterClipAnimation[] clips = importer.clipAnimations;
        if (clips == null || clips.Length == 0)
        {
            clips = importer.defaultClipAnimations;
        }

        if (clips != null && clips.Length > 0)
        {
            foreach (var clip in clips)
            {
                if (clip.loopTime != shouldLoop)
                {
                    clip.loopTime = shouldLoop;
                    clip.loopPose = shouldLoop;
                    changed = true;
                }
                if (!clip.lockRootRotation || !clip.lockRootHeightY || !clip.lockRootPositionXZ ||
                    !clip.keepOriginalOrientation || !clip.keepOriginalPositionY || !clip.keepOriginalPositionXZ)
                {
                    clip.lockRootRotation = true;
                    clip.lockRootHeightY = true;
                    clip.lockRootPositionXZ = true;
                    clip.keepOriginalOrientation = true;
                    clip.keepOriginalPositionY = true;
                    clip.keepOriginalPositionXZ = true;
                    changed = true;
                }
            }

            if (changed)
            {
                importer.clipAnimations = clips;
            }
        }

        if (changed)
        {
            importer.SaveAndReimport();
            Debug.Log($"[PlayerAnimatorSetup] Reimported '{fbxPath}' as Humanoid (Avatar={sourceAvatar.name}, loop={shouldLoop}).");
        }
    }

    private static void EnsureParameter(AnimatorController controller, string name, AnimatorControllerParameterType type)
    {
        foreach (var p in controller.parameters)
        {
            if (p.name == name && p.type == type) return;
        }
        controller.AddParameter(name, type);
    }

    private static void SetTransition(AnimatorState from, AnimatorState to, float duration, params AnimatorCondition[] conditions)
    {
        AnimatorStateTransition transition = null;
        foreach (var t in from.transitions)
        {
            if (t.destinationState == to)
            {
                transition = t;
                break;
            }
        }
        if (transition == null)
        {
            transition = from.AddTransition(to);
        }
        transition.hasExitTime = false;
        transition.duration = duration;
        transition.hasFixedDuration = true;
        transition.canTransitionToSelf = false;
        transition.conditions = conditions;
    }

    private static void SetAnyStateTransition(AnimatorStateMachine sm, AnimatorState to, float duration, params AnimatorCondition[] conditions)
    {
        AnimatorStateTransition transition = null;
        foreach (var t in sm.anyStateTransitions)
        {
            if (t.destinationState == to)
            {
                transition = t;
                break;
            }
        }
        if (transition == null)
        {
            transition = sm.AddAnyStateTransition(to);
        }
        transition.hasExitTime = false;
        transition.duration = duration;
        transition.hasFixedDuration = true;
        transition.canTransitionToSelf = false;
        transition.conditions = conditions;
    }

    private static AnimationClip LoadAnimationClip(string path)
    {
        Object[] assets = AssetDatabase.LoadAllAssetsAtPath(path);
        if (assets == null) return null;

        foreach (var a in assets)
        {
            if (a is AnimationClip clip && !clip.name.StartsWith("__preview__"))
            {
                return clip;
            }
        }
        return null;
    }

    private static void AssignToSceneCharacter(AnimatorController controller, Avatar ajAvatar)
    {
        GameObject player = GameObject.Find("PlayerCharacter");
        if (player == null)
        {
            HumanoidMotionController hmc = Object.FindAnyObjectByType<HumanoidMotionController>();
            if (hmc != null) player = hmc.gameObject;
        }

        if (player != null)
        {
            Animator animator = player.GetComponent<Animator>();
            if (animator == null)
            {
                animator = player.AddComponent<Animator>();
            }

            animator.runtimeAnimatorController = controller;
            animator.avatar = ajAvatar;
            animator.applyRootMotion = false;

            HumanoidMotionController motionController = player.GetComponent<HumanoidMotionController>();
            if (motionController != null)
            {
                var animField = typeof(HumanoidMotionController).GetField("animator",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
                if (animField != null)
                {
                    animField.SetValue(motionController, animator);
                }

                var keepIdleField = typeof(HumanoidMotionController).GetField("keepIdleAnimation",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
                if (keepIdleField != null)
                {
                    keepIdleField.SetValue(motionController, false);
                }
            }

            EditorUtility.SetDirty(player);
            EditorSceneManager.MarkSceneDirty(player.scene);
            EditorSceneManager.SaveScene(player.scene);
            Debug.Log($"[PlayerAnimatorSetup] Assigned PlayerAnimator & AjAvatar to '{player.name}' and saved '{player.scene.name}'.");
        }
        else
        {
            Debug.LogWarning("[PlayerAnimatorSetup] PlayerCharacter GameObject not found in current scene.");
        }
    }
}
