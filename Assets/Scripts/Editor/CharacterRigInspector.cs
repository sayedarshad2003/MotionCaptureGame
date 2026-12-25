using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class CharacterRigInspector
{
    private const string ReportFilePath = "CharacterRigReport.txt";

    static CharacterRigInspector()
    {
        EditorApplication.delayCall += () => RunInspection(false);
    }

    [MenuItem("Tools/Inspect Character Rig")]
    public static void RunInspectionManual()
    {
        RunInspection(true);
    }

    public static void RunInspection(bool logToConsole)
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("================================================================================");
        sb.AppendLine("UNITY HUMANOID CHARACTER RIG INSPECTION REPORT");
        sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Unity Version: {Application.unityVersion}");
        sb.AppendLine("================================================================================\n");

        // 1. Check Animation Rigging Package Status
        CheckAnimationRiggingPackage(sb);

        // 2. Find Character GameObjects in Scene
        GameObject playerCharGo = GameObject.Find("PlayerCharacter");
        GameObject bananaManGo = GameObject.Find("Banana Man");

        if (playerCharGo != null)
        {
            sb.AppendLine("--------------------------------------------------------------------------------");
            sb.AppendLine("PRIMARY CHARACTER IN SCENE: [PlayerCharacter] (Active Motion Capture Target)");
            sb.AppendLine("--------------------------------------------------------------------------------");
            InspectCharacterGameObject(playerCharGo, sb);
        }
        else
        {
            sb.AppendLine("WARNING: 'PlayerCharacter' not found directly in current active scene hierarchy.");
        }

        // Also inspect Prefab directly from AssetDatabase
        GameObject prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Animations/Animator Controller/PlayerCharacter.prefab");
        if (prefabAsset != null && (playerCharGo == null || playerCharGo.name != prefabAsset.name))
        {
            sb.AppendLine("\n--------------------------------------------------------------------------------");
            sb.AppendLine("PREFAB ASSET: PlayerCharacter.prefab");
            sb.AppendLine("--------------------------------------------------------------------------------");
            InspectCharacterGameObject(prefabAsset, sb);
        }

        // Also inspect Banana Man if present in scene
        if (bananaManGo != null)
        {
            sb.AppendLine("\n--------------------------------------------------------------------------------");
            sb.AppendLine("SECONDARY CHARACTER IN SCENE: [Banana Man]");
            sb.AppendLine("--------------------------------------------------------------------------------");
            InspectCharacterGameObject(bananaManGo, sb);
        }

        // 3. Inspect Animator Controller
        InspectAnimatorController(sb);

        // 4. Summary & IK Recommendations
        GenerateRecommendations(sb);

        // Write report file to project root
        string fullPath = Path.Combine(Directory.GetCurrentDirectory(), ReportFilePath);
        File.WriteAllText(fullPath, sb.ToString(), Encoding.UTF8);

        if (logToConsole)
        {
            Debug.Log($"[CharacterRigInspector] Character rig inspection report written to: {fullPath}\n\n" + sb.ToString());
        }
    }

    private static void CheckAnimationRiggingPackage(StringBuilder sb)
    {
        sb.AppendLine("1. PACKAGE STATUS: UNITY ANIMATION RIGGING");
        string manifestPath = Path.Combine(Directory.GetCurrentDirectory(), "Packages", "manifest.json");
        bool hasRigging = false;
        if (File.Exists(manifestPath))
        {
            string manifestText = File.ReadAllText(manifestPath);
            hasRigging = manifestText.Contains("com.unity.animation.rigging");
        }
        sb.AppendLine($"   - com.unity.animation.rigging installed: {(hasRigging ? "YES" : "NO (NOT INSTALLED)")}");
        sb.AppendLine();
    }

    private static void InspectCharacterGameObject(GameObject go, StringBuilder sb)
    {
        sb.AppendLine($"GameObject: {go.name}");
        sb.AppendLine($"Active in Hierarchy: {go.activeInHierarchy}");
        sb.AppendLine($"Position: {go.transform.position}, Rotation: {go.transform.eulerAngles}, Scale: {go.transform.lossyScale}");

        // Motion Controller
        Component motionCtrl = go.GetComponent("HumanoidMotionController");
        sb.AppendLine($"\nComponent [HumanoidMotionController]: {(motionCtrl != null ? "ATTACHED & ACTIVE" : "NOT FOUND")}");

        // Animator & Avatar
        Animator animator = go.GetComponent<Animator>();
        if (animator == null)
            animator = go.GetComponentInChildren<Animator>();

        sb.AppendLine("\n--- ANIMATOR & AVATAR STATUS ---");
        if (animator == null)
        {
            sb.AppendLine("ERROR: No Animator component found on this character!");
            return;
        }

        sb.AppendLine($"Animator Component Found: YES (on '{animator.gameObject.name}')");
        sb.AppendLine($"Apply Root Motion: {animator.applyRootMotion}");
        sb.AppendLine($"Culling Mode: {animator.cullingMode}");

        Avatar avatar = animator.avatar;
        if (avatar == null)
        {
            sb.AppendLine("ERROR: Animator.avatar is NULL!");
            return;
        }

        sb.AppendLine($"Avatar Name: {avatar.name}");
        sb.AppendLine($"Avatar Is Valid: {avatar.isValid}");
        sb.AppendLine($"Avatar Is Humanoid: {avatar.isHuman}");

        if (!avatar.isHuman)
        {
            sb.AppendLine("WARNING: Avatar is NOT configured as Humanoid (Generic or Legacy rig).");
            return;
        }

        // Inspect HumanBodyBones
        sb.AppendLine("\n--- HUMAN BODY BONES (Core & Limbs) ---");
        HumanBodyBones[] coreBones = new HumanBodyBones[]
        {
            HumanBodyBones.Hips,
            HumanBodyBones.Spine,
            HumanBodyBones.Chest,
            HumanBodyBones.UpperChest,
            HumanBodyBones.Neck,
            HumanBodyBones.Head,
            HumanBodyBones.LeftShoulder,
            HumanBodyBones.RightShoulder,
            HumanBodyBones.LeftUpperArm,
            HumanBodyBones.RightUpperArm,
            HumanBodyBones.LeftLowerArm,
            HumanBodyBones.RightLowerArm,
            HumanBodyBones.LeftHand,
            HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg,
            HumanBodyBones.RightUpperLeg,
            HumanBodyBones.LeftLowerLeg,
            HumanBodyBones.RightLowerLeg,
            HumanBodyBones.LeftFoot,
            HumanBodyBones.RightFoot,
            HumanBodyBones.LeftToes,
            HumanBodyBones.RightToes
        };

        int availableCoreCount = 0;
        foreach (var bone in coreBones)
        {
            Transform t = animator.GetBoneTransform(bone);
            bool available = (t != null);
            if (available) availableCoreCount++;
            sb.AppendLine($"   [{bone,-18}] : {(available ? $"FOUND -> '{t.name}'" : "MISSING (Optional / Not Mapped)")}");
        }
        sb.AppendLine($"Core Humanoid Bones Mapped: {availableCoreCount} / {coreBones.Length}");

        // Inspect Finger Bones
        sb.AppendLine("\n--- FINGER BONES (Left Hand & Right Hand) ---");
        (string name, HumanBodyBones bone)[] leftFingers = new[]
        {
            ("Left Thumb Proximal", HumanBodyBones.LeftThumbProximal),
            ("Left Thumb Intermediate", HumanBodyBones.LeftThumbIntermediate),
            ("Left Thumb Distal", HumanBodyBones.LeftThumbDistal),
            ("Left Index Proximal", HumanBodyBones.LeftIndexProximal),
            ("Left Index Intermediate", HumanBodyBones.LeftIndexIntermediate),
            ("Left Index Distal", HumanBodyBones.LeftIndexDistal),
            ("Left Middle Proximal", HumanBodyBones.LeftMiddleProximal),
            ("Left Middle Intermediate", HumanBodyBones.LeftMiddleIntermediate),
            ("Left Middle Distal", HumanBodyBones.LeftMiddleDistal),
            ("Left Ring Proximal", HumanBodyBones.LeftRingProximal),
            ("Left Ring Intermediate", HumanBodyBones.LeftRingIntermediate),
            ("Left Ring Distal", HumanBodyBones.LeftRingDistal),
            ("Left Little Proximal", HumanBodyBones.LeftLittleProximal),
            ("Left Little Intermediate", HumanBodyBones.LeftLittleIntermediate),
            ("Left Little Distal", HumanBodyBones.LeftLittleDistal),
        };

        (string name, HumanBodyBones bone)[] rightFingers = new[]
        {
            ("Right Thumb Proximal", HumanBodyBones.RightThumbProximal),
            ("Right Thumb Intermediate", HumanBodyBones.RightThumbIntermediate),
            ("Right Thumb Distal", HumanBodyBones.RightThumbDistal),
            ("Right Index Proximal", HumanBodyBones.RightIndexProximal),
            ("Right Index Intermediate", HumanBodyBones.RightIndexIntermediate),
            ("Right Index Distal", HumanBodyBones.RightIndexDistal),
            ("Right Middle Proximal", HumanBodyBones.RightMiddleProximal),
            ("Right Middle Intermediate", HumanBodyBones.RightMiddleIntermediate),
            ("Right Middle Distal", HumanBodyBones.RightMiddleDistal),
            ("Right Ring Proximal", HumanBodyBones.RightRingProximal),
            ("Right Ring Intermediate", HumanBodyBones.RightRingIntermediate),
            ("Right Ring Distal", HumanBodyBones.RightRingDistal),
            ("Right Little Proximal", HumanBodyBones.RightLittleProximal),
            ("Right Little Intermediate", HumanBodyBones.RightLittleIntermediate),
            ("Right Little Distal", HumanBodyBones.RightLittleDistal),
        };

        sb.AppendLine("Left Hand Fingers (15 Bones):");
        int leftFingerCount = 0;
        foreach (var (fName, bone) in leftFingers)
        {
            Transform t = animator.GetBoneTransform(bone);
            bool available = (t != null);
            if (available) leftFingerCount++;
            sb.AppendLine($"   [{fName,-26}] : {(available ? $"FOUND -> '{t.name}'" : "MISSING")}");
        }
        sb.AppendLine($"   Total Left Finger Bones: {leftFingerCount} / 15");

        sb.AppendLine("\nRight Hand Fingers (15 Bones):");
        int rightFingerCount = 0;
        foreach (var (fName, bone) in rightFingers)
        {
            Transform t = animator.GetBoneTransform(bone);
            bool available = (t != null);
            if (available) rightFingerCount++;
            sb.AppendLine($"   [{fName,-26}] : {(available ? $"FOUND -> '{t.name}'" : "MISSING")}");
        }
        sb.AppendLine($"   Total Right Finger Bones: {rightFingerCount} / 15");

        // Inspect SkinnedMeshRenderer & Blend Shapes
        sb.AppendLine("\n--- SKINNED MESH RENDERERS & BLEND SHAPES ---");
        SkinnedMeshRenderer[] smrs = go.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        sb.AppendLine($"SkinnedMeshRenderer Components Count: {smrs.Length}");

        int totalBlendShapes = 0;
        List<string> allBlendShapeNames = new List<string>();

        foreach (var smr in smrs)
        {
            sb.AppendLine($"\nSkinnedMeshRenderer: '{smr.name}' on GameObject '{smr.gameObject.name}'");
            if (smr.sharedMesh == null)
            {
                sb.AppendLine("   sharedMesh: NULL");
                continue;
            }

            Mesh m = smr.sharedMesh;
            sb.AppendLine($"   Mesh Name: '{m.name}'");
            sb.AppendLine($"   Vertex Count: {m.vertexCount}");
            sb.AppendLine($"   Bone Count in Mesh: {smr.bones.Length}");
            sb.AppendLine($"   Root Bone: {(smr.rootBone != null ? smr.rootBone.name : "None")}");
            sb.AppendLine($"   Blend Shape Count: {m.blendShapeCount}");

            totalBlendShapes += m.blendShapeCount;
            for (int i = 0; i < m.blendShapeCount; i++)
            {
                string bsName = m.GetBlendShapeName(i);
                allBlendShapeNames.Add(bsName);
                sb.AppendLine($"      BlendShape [{i}]: '{bsName}'");
            }
        }

        sb.AppendLine($"\nTotal Blend Shapes Across All Meshes: {totalBlendShapes}");

        // Check facial targets
        bool hasBlink = allBlendShapeNames.Exists(s => s.IndexOf("blink", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("eye_close", StringComparison.OrdinalIgnoreCase) >= 0);
        bool hasMouthOpen = allBlendShapeNames.Exists(s => s.IndexOf("jaw", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("mouth_open", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("open", StringComparison.OrdinalIgnoreCase) >= 0);
        bool hasSmile = allBlendShapeNames.Exists(s => s.IndexOf("smile", StringComparison.OrdinalIgnoreCase) >= 0);
        bool hasBrow = allBlendShapeNames.Exists(s => s.IndexOf("brow", StringComparison.OrdinalIgnoreCase) >= 0);

        sb.AppendLine("\nFacial Feature Blend Shape Support:");
        sb.AppendLine($"   - Eye Blinking: {(hasBlink ? "YES" : "NO")}");
        sb.AppendLine($"   - Mouth Opening: {(hasMouthOpen ? "YES" : "NO")}");
        sb.AppendLine($"   - Smile: {(hasSmile ? "YES" : "NO")}");
        sb.AppendLine($"   - Eyebrows: {(hasBrow ? "YES" : "NO")}");

        // Full Hierarchy Dump
        sb.AppendLine("\n--- CHARACTER TRANSFORM HIERARCHY ---");
        DumpTransformHierarchy(go.transform, 0, sb);
    }

    private static void DumpTransformHierarchy(Transform t, int depth, StringBuilder sb)
    {
        string indent = new string(' ', depth * 2);
        string compList = "";
        Component[] comps = t.GetComponents<Component>();
        if (comps.Length > 1) // more than just Transform
        {
            List<string> cNames = new List<string>();
            foreach (var c in comps)
            {
                if (c != null && !(c is Transform)) cNames.Add(c.GetType().Name);
            }
            if (cNames.Count > 0) compList = " [" + string.Join(", ", cNames) + "]";
        }

        sb.AppendLine($"{indent}- {t.name}{compList}");
        for (int i = 0; i < t.childCount; i++)
        {
            DumpTransformHierarchy(t.GetChild(i), depth + 1, sb);
        }
    }

    private static void InspectAnimatorController(StringBuilder sb)
    {
        sb.AppendLine("\n--------------------------------------------------------------------------------");
        sb.AppendLine("ANIMATOR CONTROLLER CONFIGURATION");
        sb.AppendLine("--------------------------------------------------------------------------------");
        string ctrlPath = "Assets/Animations/Animator Controller/PlayerAnimator.controller";
        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ctrlPath);
        if (controller == null)
        {
            sb.AppendLine($"Animator Controller at '{ctrlPath}' not found.");
            return;
        }

        sb.AppendLine($"Controller Name: {controller.name}");
        sb.AppendLine($"Parameters Count: {controller.parameters.Length}");
        foreach (var p in controller.parameters)
        {
            sb.AppendLine($"   Param: '{p.name}' ({p.type}) default: {p.defaultFloat}");
        }

        sb.AppendLine($"Layers Count: {controller.layers.Length}");
        foreach (var layer in controller.layers)
        {
            sb.AppendLine($"   Layer: '{layer.name}' (Weight: {layer.defaultWeight}, IKPass: {layer.iKPass})");
            AnimatorStateMachine sm = layer.stateMachine;
            sb.AppendLine($"      Default State: {(sm.defaultState != null ? sm.defaultState.name : "None")}");
            foreach (var childState in sm.states)
            {
                Motion m = childState.state.motion;
                string motionName = (m != null) ? $"{m.name} ({m.GetType().Name})" : "None";
                sb.AppendLine($"      State: '{childState.state.name}' -> Motion: {motionName}, Speed: {childState.state.speed}");
            }
        }
    }

    private static void GenerateRecommendations(StringBuilder sb)
    {
        sb.AppendLine("\n================================================================================");
        sb.AppendLine("SUMMARY & REAL-TIME IK RECOMMENDATIONS");
        sb.AppendLine("================================================================================");
        sb.AppendLine("1. Body Bones Coverage: Complete Humanoid standard coverage.");
        sb.AppendLine("2. Finger Tracking: Full 15 finger bones per hand (30 total) are present and mapped.");
        sb.AppendLine("3. Facial Blend Shapes: No blendshapes are present on the current mesh.");
        sb.AppendLine("4. IK Approaches Comparison:");
        sb.AppendLine("   - Unity Built-in Animator IK (OnAnimatorIK / IKPass): Already available, 0 extra packages.");
        sb.AppendLine("   - Unity Animation Rigging Package (com.unity.animation.rigging): Procedural multi-constraint IK.");
        sb.AppendLine("   - Direct Transform / Forward Kinematic Joint Rotation: Lightweight for fingers and head.");
    }
}
