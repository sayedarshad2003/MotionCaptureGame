using System;
using System.Collections.Generic;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Controls real-time hand gesture animations, finger posing, and upper-body reactions (e.g. Waving 'Hi!')
/// on a Unity Humanoid avatar, driven by MediaPipe Holistic tracking or keyboard debug controls.
/// </summary>
[RequireComponent(typeof(Animator))]
public class HumanoidHandGestureAnimator : MonoBehaviour
{
    public enum HandGesture
    {
        NONE,
        WAVE,        // Waving hand to say 'Hi!'
        OPEN_PALM,   // Open flat palm / high five
        FIST,        // Closed fist
        THUMBS_UP,   // Thumbs up gesture
        THUMBS_DOWN, // Thumbs down gesture
        POINTING,    // Index finger pointing
        PEACE,       // Peace / Victory V-sign
        ROCK_ON,     // Rock / Horns sign
        OK_SIGN,     // OK sign
        PINCH        // Thumb and index pinch
    }

    [Header("Gesture Settings")]
    [Tooltip("Smoothing transition speed between gestures.")]
    [SerializeField, Range(2f, 25f)] private float transitionSpeed = 12f;

    [Tooltip("Speed of the waving motion when saying 'Hi'.")]
    [SerializeField, Range(3f, 15f)] private float waveFrequency = 8.5f;

    [Tooltip("Amplitude (angle) of the waving hand oscillation.")]
    [SerializeField, Range(10f, 40f)] private float waveAmplitude = 24f;

    [Header("Current Live Gestures (Read-Only)")]
    [SerializeField] private HandGesture leftGesture = HandGesture.NONE;
    [SerializeField] private HandGesture rightGesture = HandGesture.NONE;

    [Header("Keyboard Controls")]
    [Tooltip("Allows keyboard shortcuts (H=Wave/Hi, T=ThumbsUp, P=Peace, 1=Point, F=Fist, O=Open, R=RockOn, K=OK).")]
    [SerializeField] private bool enableKeyboardTesting = true;

    // Animator & Bone references
    private Animator animator;

    // Arm bones for waving & posing
    private Transform leftUpperArm;
    private Transform leftLowerArm;
    private Transform leftHand;

    private Transform rightUpperArm;
    private Transform rightLowerArm;
    private Transform rightHand;

    // Finger joint structs
    private class FingerBones
    {
        public Transform proximal;
        public Transform intermediate;
        public Transform distal;
    }

    private class HandRig
    {
        public bool isRight;
        public Transform upperArm;
        public Transform lowerArm;
        public Transform hand;

        public FingerBones thumb = new FingerBones();
        public FingerBones index = new FingerBones();
        public FingerBones middle = new FingerBones();
        public FingerBones ring = new FingerBones();
        public FingerBones pinky = new FingerBones();

        // Blend weights (0 = normal animated pose, 1 = full gesture pose)
        public float armWeight = 0f;
        public float waveBlend = 0f;

        // Current curl values (0 = straight/open, 1 = fully curled)
        public float thumbCurl = 0f;
        public float indexCurl = 0f;
        public float middleCurl = 0f;
        public float ringCurl = 0f;
        public float pinkyCurl = 0f;

        // Spread values (-1 = inward, 0 = neutral, +1 = spread outward)
        public float spread = 0f;
    }

    private HandRig leftRig = new HandRig { isRight = false };
    private HandRig rightRig = new HandRig { isRight = true };

    private void Awake()
    {
        animator = GetComponent<Animator>();
        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        InitializeBones();
    }

    private void InitializeBones()
    {
        if (animator == null || !animator.isHuman) return;

        // Left Arm
        leftUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        leftLowerArm = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        leftRig.upperArm = leftUpperArm;
        leftRig.lowerArm = leftLowerArm;
        leftRig.hand = leftHand;

        // Left Fingers
        leftRig.thumb.proximal = animator.GetBoneTransform(HumanBodyBones.LeftThumbProximal);
        leftRig.thumb.intermediate = animator.GetBoneTransform(HumanBodyBones.LeftThumbIntermediate);
        leftRig.thumb.distal = animator.GetBoneTransform(HumanBodyBones.LeftThumbDistal);

        leftRig.index.proximal = animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
        leftRig.index.intermediate = animator.GetBoneTransform(HumanBodyBones.LeftIndexIntermediate);
        leftRig.index.distal = animator.GetBoneTransform(HumanBodyBones.LeftIndexDistal);

        leftRig.middle.proximal = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
        leftRig.middle.intermediate = animator.GetBoneTransform(HumanBodyBones.LeftMiddleIntermediate);
        leftRig.middle.distal = animator.GetBoneTransform(HumanBodyBones.LeftMiddleDistal);

        leftRig.ring.proximal = animator.GetBoneTransform(HumanBodyBones.LeftRingProximal);
        leftRig.ring.intermediate = animator.GetBoneTransform(HumanBodyBones.LeftRingIntermediate);
        leftRig.ring.distal = animator.GetBoneTransform(HumanBodyBones.LeftRingDistal);

        leftRig.pinky.proximal = animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
        leftRig.pinky.intermediate = animator.GetBoneTransform(HumanBodyBones.LeftLittleIntermediate);
        leftRig.pinky.distal = animator.GetBoneTransform(HumanBodyBones.LeftLittleDistal);

        // Right Arm
        rightUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        rightLowerArm = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
        rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
        rightRig.upperArm = rightUpperArm;
        rightRig.lowerArm = rightLowerArm;
        rightRig.hand = rightHand;

        // Right Fingers
        rightRig.thumb.proximal = animator.GetBoneTransform(HumanBodyBones.RightThumbProximal);
        rightRig.thumb.intermediate = animator.GetBoneTransform(HumanBodyBones.RightThumbIntermediate);
        rightRig.thumb.distal = animator.GetBoneTransform(HumanBodyBones.RightThumbDistal);

        rightRig.index.proximal = animator.GetBoneTransform(HumanBodyBones.RightIndexProximal);
        rightRig.index.intermediate = animator.GetBoneTransform(HumanBodyBones.RightIndexIntermediate);
        rightRig.index.distal = animator.GetBoneTransform(HumanBodyBones.RightIndexDistal);

        rightRig.middle.proximal = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
        rightRig.middle.intermediate = animator.GetBoneTransform(HumanBodyBones.RightMiddleIntermediate);
        rightRig.middle.distal = animator.GetBoneTransform(HumanBodyBones.RightMiddleDistal);

        rightRig.ring.proximal = animator.GetBoneTransform(HumanBodyBones.RightRingProximal);
        rightRig.ring.intermediate = animator.GetBoneTransform(HumanBodyBones.RightRingIntermediate);
        rightRig.ring.distal = animator.GetBoneTransform(HumanBodyBones.RightRingDistal);

        rightRig.pinky.proximal = animator.GetBoneTransform(HumanBodyBones.RightLittleProximal);
        rightRig.pinky.intermediate = animator.GetBoneTransform(HumanBodyBones.RightLittleIntermediate);
        rightRig.pinky.distal = animator.GetBoneTransform(HumanBodyBones.RightLittleDistal);
    }

    public void SetLeftGesture(string gestureName)
    {
        leftGesture = ParseGestureName(gestureName);
    }

    public void SetRightGesture(string gestureName)
    {
        rightGesture = ParseGestureName(gestureName);
    }

    public string GetLeftGestureName() => leftGesture.ToString();
    public string GetRightGestureName() => rightGesture.ToString();

    private HandGesture ParseGestureName(string name)
    {
        if (string.IsNullOrEmpty(name)) return HandGesture.NONE;
        string upper = name.Trim().ToUpperInvariant();
        if (upper == "WAVE" || upper == "HI" || upper == "HII" || upper == "WAVING") return HandGesture.WAVE;
        if (upper == "THUMBS_UP" || upper == "THUMB_UP") return HandGesture.THUMBS_UP;
        if (upper == "THUMBS_DOWN" || upper == "THUMB_DOWN") return HandGesture.THUMBS_DOWN;
        if (upper == "PEACE" || upper == "VICTORY") return HandGesture.PEACE;
        if (upper == "POINTING" || upper == "POINT") return HandGesture.POINTING;
        if (upper == "FIST") return HandGesture.FIST;
        if (upper == "OPEN_PALM" || upper == "OPEN") return HandGesture.OPEN_PALM;
        if (upper == "ROCK_ON" || upper == "ROCK") return HandGesture.ROCK_ON;
        if (upper == "OK_SIGN" || upper == "OK") return HandGesture.OK_SIGN;
        if (upper == "PINCH") return HandGesture.PINCH;
        return HandGesture.NONE;
    }

    private void Update()
    {
        if (enableKeyboardTesting)
        {
            HandleKeyboardTesting();
        }
    }

    private void HandleKeyboardTesting()
    {
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb == null) return;

        if (kb.hKey.wasPressedThisFrame) { rightGesture = HandGesture.WAVE; }
        else if (kb.tKey.wasPressedThisFrame) { rightGesture = HandGesture.THUMBS_UP; }
        else if (kb.pKey.wasPressedThisFrame) { rightGesture = HandGesture.PEACE; }
        else if (kb.digit1Key.wasPressedThisFrame) { rightGesture = HandGesture.POINTING; }
        else if (kb.fKey.wasPressedThisFrame) { rightGesture = HandGesture.FIST; }
        else if (kb.oKey.wasPressedThisFrame) { rightGesture = HandGesture.OPEN_PALM; }
        else if (kb.rKey.wasPressedThisFrame) { rightGesture = HandGesture.ROCK_ON; }
        else if (kb.kKey.wasPressedThisFrame) { rightGesture = HandGesture.OK_SIGN; }
        else if (kb.digit0Key.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame)
        {
            rightGesture = HandGesture.NONE;
            leftGesture = HandGesture.NONE;
        }
#endif
    }

    private void LateUpdate()
    {
        // Animate left & right hands after Animator has computed base locomotion
        UpdateHandRig(leftRig, leftGesture);
        UpdateHandRig(rightRig, rightGesture);
    }

    private void UpdateHandRig(HandRig rig, HandGesture gesture)
    {
        float dt = Time.deltaTime;

        // Determine targets based on gesture
        float targetThumbCurl = 0f;
        float targetIndexCurl = 0f;
        float targetMiddleCurl = 0f;
        float targetRingCurl = 0f;
        float targetPinkyCurl = 0f;
        float targetSpread = 0f;

        float targetArmWeight = 0f;
        float targetWaveBlend = 0f;

        switch (gesture)
        {
            case HandGesture.WAVE:
                // Raise arm and wave back & forth saying 'Hi!'
                targetArmWeight = 1f;
                targetWaveBlend = 1f;
                targetThumbCurl = 0.1f;
                targetIndexCurl = 0f;
                targetMiddleCurl = 0f;
                targetRingCurl = 0f;
                targetPinkyCurl = 0f;
                targetSpread = 0.35f;
                break;

            case HandGesture.THUMBS_UP:
                targetArmWeight = 0.85f;
                targetThumbCurl = 0f;     // Thumb straight up
                targetIndexCurl = 0.85f;  // Fingers curled into fist
                targetMiddleCurl = 0.90f;
                targetRingCurl = 0.90f;
                targetPinkyCurl = 0.90f;
                break;

            case HandGesture.THUMBS_DOWN:
                targetArmWeight = 0.85f;
                targetThumbCurl = 0.1f;
                targetIndexCurl = 0.85f;
                targetMiddleCurl = 0.90f;
                targetRingCurl = 0.90f;
                targetPinkyCurl = 0.90f;
                break;

            case HandGesture.PEACE:
                targetArmWeight = 0.75f;
                targetThumbCurl = 0.70f;
                targetIndexCurl = 0f;     // Index & Middle straight
                targetMiddleCurl = 0f;
                targetRingCurl = 0.88f;   // Ring & Pinky curled
                targetPinkyCurl = 0.90f;
                targetSpread = 0.5f;      // V spread
                break;

            case HandGesture.POINTING:
                targetArmWeight = 0.85f;
                targetThumbCurl = 0.65f;
                targetIndexCurl = 0f;     // Index pointing
                targetMiddleCurl = 0.90f;
                targetRingCurl = 0.90f;
                targetPinkyCurl = 0.90f;
                break;

            case HandGesture.FIST:
                targetThumbCurl = 0.80f;
                targetIndexCurl = 0.90f;
                targetMiddleCurl = 0.90f;
                targetRingCurl = 0.90f;
                targetPinkyCurl = 0.90f;
                break;

            case HandGesture.OPEN_PALM:
                targetThumbCurl = 0.05f;
                targetIndexCurl = 0f;
                targetMiddleCurl = 0f;
                targetRingCurl = 0f;
                targetPinkyCurl = 0f;
                targetSpread = 0.25f;
                break;

            case HandGesture.ROCK_ON:
                targetArmWeight = 0.75f;
                targetThumbCurl = 0.65f;
                targetIndexCurl = 0f;     // Index & Pinky straight
                targetMiddleCurl = 0.90f;
                targetRingCurl = 0.90f;
                targetPinkyCurl = 0f;
                targetSpread = 0.4f;
                break;

            case HandGesture.OK_SIGN:
                targetThumbCurl = 0.50f;
                targetIndexCurl = 0.55f;  // Touch thumb and index
                targetMiddleCurl = 0.1f;  // Other 3 extended
                targetRingCurl = 0.1f;
                targetPinkyCurl = 0.1f;
                break;

            case HandGesture.PINCH:
                targetThumbCurl = 0.45f;
                targetIndexCurl = 0.50f;
                targetMiddleCurl = 0.60f;
                targetRingCurl = 0.60f;
                targetPinkyCurl = 0.60f;
                break;

            case HandGesture.NONE:
            default:
                targetArmWeight = 0f;
                targetWaveBlend = 0f;
                targetThumbCurl = 0f;
                targetIndexCurl = 0f;
                targetMiddleCurl = 0f;
                targetRingCurl = 0f;
                targetPinkyCurl = 0f;
                targetSpread = 0f;
                break;
        }

        // Smoothly interpolate weights
        rig.armWeight = Mathf.MoveTowards(rig.armWeight, targetArmWeight, transitionSpeed * 0.5f * dt);
        rig.waveBlend = Mathf.MoveTowards(rig.waveBlend, targetWaveBlend, transitionSpeed * dt);
        rig.thumbCurl = Mathf.MoveTowards(rig.thumbCurl, targetThumbCurl, transitionSpeed * dt);
        rig.indexCurl = Mathf.MoveTowards(rig.indexCurl, targetIndexCurl, transitionSpeed * dt);
        rig.middleCurl = Mathf.MoveTowards(rig.middleCurl, targetMiddleCurl, transitionSpeed * dt);
        rig.ringCurl = Mathf.MoveTowards(rig.ringCurl, targetRingCurl, transitionSpeed * dt);
        rig.pinkyCurl = Mathf.MoveTowards(rig.pinkyCurl, targetPinkyCurl, transitionSpeed * dt);
        rig.spread = Mathf.MoveTowards(rig.spread, targetSpread, transitionSpeed * dt);

        // Apply Arm Pose (Waving 'Hi' / Raising Hand)
        ApplyArmGesture(rig, gesture);

        // Apply Finger Curls
        ApplyFingerCurl(rig.thumb, rig.thumbCurl, isThumb: true, isRight: rig.isRight);
        ApplyFingerCurl(rig.index, rig.indexCurl, isThumb: false, isRight: rig.isRight, spread: rig.spread * (rig.isRight ? -1f : 1f));
        ApplyFingerCurl(rig.middle, rig.middleCurl, isThumb: false, isRight: rig.isRight, spread: 0f);
        ApplyFingerCurl(rig.ring, rig.ringCurl, isThumb: false, isRight: rig.isRight, spread: rig.spread * (rig.isRight ? 0.5f : -0.5f));
        ApplyFingerCurl(rig.pinky, rig.pinkyCurl, isThumb: false, isRight: rig.isRight, spread: rig.spread * (rig.isRight ? 1f : -1f));
    }

    private void ApplyArmGesture(HandRig rig, HandGesture gesture)
    {
        if (rig.armWeight <= 0.001f || rig.upperArm == null || rig.lowerArm == null || rig.hand == null)
            return;

        float sideSign = rig.isRight ? 1f : -1f;

        if (gesture == HandGesture.WAVE || rig.waveBlend > 0.01f)
        {
            // Upper Arm: Raise outwards and up
            Quaternion upperArmWave = Quaternion.Euler(-30f, sideSign * 65f, sideSign * -55f);
            rig.upperArm.localRotation = Quaternion.Slerp(rig.upperArm.localRotation, upperArmWave, rig.armWeight);

            // Forearm: Bend upwards towards shoulder/head
            Quaternion lowerArmWave = Quaternion.Euler(0f, 0f, sideSign * -85f);
            rig.lowerArm.localRotation = Quaternion.Slerp(rig.lowerArm.localRotation, lowerArmWave, rig.armWeight);

            // Hand: Sinusoidal waving oscillation left-to-right (Saying 'Hi!')
            float waveAngle = Mathf.Sin(Time.time * waveFrequency) * waveAmplitude * rig.waveBlend;
            Quaternion handWave = Quaternion.Euler(0f, waveAngle, sideSign * 10f);
            rig.hand.localRotation = Quaternion.Slerp(rig.hand.localRotation, handWave, rig.armWeight);
        }
        else if (gesture == HandGesture.THUMBS_UP)
        {
            // Bring hand forward and upright for a crisp thumbs-up
            Quaternion upperArmPose = Quaternion.Euler(20f, sideSign * 25f, sideSign * -35f);
            Quaternion lowerArmPose = Quaternion.Euler(0f, 0f, sideSign * -65f);
            Quaternion handPose = Quaternion.Euler(-10f, sideSign * -25f, sideSign * 35f);

            rig.upperArm.localRotation = Quaternion.Slerp(rig.upperArm.localRotation, upperArmPose, rig.armWeight);
            rig.lowerArm.localRotation = Quaternion.Slerp(rig.lowerArm.localRotation, lowerArmPose, rig.armWeight);
            rig.hand.localRotation = Quaternion.Slerp(rig.hand.localRotation, handPose, rig.armWeight);
        }
        else if (gesture == HandGesture.PEACE)
        {
            // Raise hand near face for V peace sign
            Quaternion upperArmPose = Quaternion.Euler(-10f, sideSign * 45f, sideSign * -45f);
            Quaternion lowerArmPose = Quaternion.Euler(0f, 0f, sideSign * -75f);
            Quaternion handPose = Quaternion.Euler(0f, sideSign * 15f, 0f);

            rig.upperArm.localRotation = Quaternion.Slerp(rig.upperArm.localRotation, upperArmPose, rig.armWeight);
            rig.lowerArm.localRotation = Quaternion.Slerp(rig.lowerArm.localRotation, lowerArmPose, rig.armWeight);
            rig.hand.localRotation = Quaternion.Slerp(rig.hand.localRotation, handPose, rig.armWeight);
        }
        else if (gesture == HandGesture.POINTING)
        {
            // Point forward
            Quaternion upperArmPose = Quaternion.Euler(45f, sideSign * 15f, sideSign * -20f);
            Quaternion lowerArmPose = Quaternion.Euler(0f, 0f, sideSign * -30f);
            Quaternion handPose = Quaternion.Euler(0f, 0f, 0f);

            rig.upperArm.localRotation = Quaternion.Slerp(rig.upperArm.localRotation, upperArmPose, rig.armWeight);
            rig.lowerArm.localRotation = Quaternion.Slerp(rig.lowerArm.localRotation, lowerArmPose, rig.armWeight);
            rig.hand.localRotation = Quaternion.Slerp(rig.hand.localRotation, handPose, rig.armWeight);
        }
        else if (gesture == HandGesture.ROCK_ON)
        {
            Quaternion upperArmPose = Quaternion.Euler(-15f, sideSign * 35f, sideSign * -50f);
            Quaternion lowerArmPose = Quaternion.Euler(0f, 0f, sideSign * -70f);
            Quaternion handPose = Quaternion.Euler(0f, 0f, 0f);

            rig.upperArm.localRotation = Quaternion.Slerp(rig.upperArm.localRotation, upperArmPose, rig.armWeight);
            rig.lowerArm.localRotation = Quaternion.Slerp(rig.lowerArm.localRotation, lowerArmPose, rig.armWeight);
            rig.hand.localRotation = Quaternion.Slerp(rig.hand.localRotation, handPose, rig.armWeight);
        }
    }

    private void ApplyFingerCurl(FingerBones finger, float curl01, bool isThumb, bool isRight, float spread = 0f)
    {
        if (finger == null || finger.proximal == null) return;

        float sideSign = isRight ? 1f : -1f;

        if (isThumb)
        {
            // Thumb rotation axis (rotates inward towards palm across Z/Y)
            float angleProx = curl01 * 35f;
            float angleInter = curl01 * 40f;
            float angleDist = curl01 * 45f;

            Quaternion qProx = Quaternion.Euler(angleProx * 0.5f, -angleProx * sideSign, -angleProx * sideSign);
            Quaternion qInter = Quaternion.Euler(0f, 0f, -angleInter * sideSign);
            Quaternion qDist = Quaternion.Euler(0f, 0f, -angleDist * sideSign);

            finger.proximal.localRotation = Quaternion.Slerp(finger.proximal.localRotation, qProx, curl01);
            if (finger.intermediate != null)
                finger.intermediate.localRotation = Quaternion.Slerp(finger.intermediate.localRotation, qInter, curl01);
            if (finger.distal != null)
                finger.distal.localRotation = Quaternion.Slerp(finger.distal.localRotation, qDist, curl01);
        }
        else
        {
            // 4 main fingers: curl along local Z/X axis (75-80 deg full curl per joint)
            float angle = curl01 * 75f;
            float spreadAngle = spread * 12f;

            Quaternion qProx = Quaternion.Euler(0f, spreadAngle, angle * sideSign);
            Quaternion qInter = Quaternion.Euler(0f, 0f, (angle * 0.95f) * sideSign);
            Quaternion qDist = Quaternion.Euler(0f, 0f, (angle * 0.85f) * sideSign);

            if (curl01 > 0.01f || Mathf.Abs(spread) > 0.01f)
            {
                finger.proximal.localRotation = Quaternion.Slerp(finger.proximal.localRotation, qProx, Mathf.Max(curl01, Mathf.Abs(spread)));
                if (finger.intermediate != null)
                    finger.intermediate.localRotation = Quaternion.Slerp(finger.intermediate.localRotation, qInter, curl01);
                if (finger.distal != null)
                    finger.distal.localRotation = Quaternion.Slerp(finger.distal.localRotation, qDist, curl01);
            }
        }
    }
}
