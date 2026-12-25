using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public class HumanoidMotionController : MonoBehaviour
{
    public enum MovementDirectionMode
    {
        WorldZ,
        CharacterFacing,
        Custom
    }

    [Header("Python API")]
    [SerializeField]
    private string apiUrl = "http://127.0.0.1:5000/api/pose";

    [SerializeField, Min(0.05f)]
    private float pollInterval = 0.1f;

    [Header("Horizontal Movement (X-Axis)")]
    [Tooltip("Movement speed along the world X-axis.")]
    [SerializeField] private float moveSpeed = 6f;

    [Tooltip("Neutral center threshold for camera image X (typically 0.5 for normalized 0-1 range).")]
    [SerializeField, Range(0.3f, 0.7f)] private float neutralCenterX = 0.5f;

    [Tooltip("Dead zone around neutral center to prevent jitter when standing still.")]
    [SerializeField, Range(0.01f, 0.15f)] private float deadZone = 0.04f;

    [Tooltip("Tracking sensitivity multiplying the horizontal body offset.")]
    [SerializeField, Min(0.5f)] private float trackingSensitivity = 2.5f;

    [Tooltip("Minimum world X boundary.")]
    [SerializeField] private float minX = -3.5f;

    [Tooltip("Maximum world X boundary.")]
    [SerializeField] private float maxX = 3.5f;

    [Tooltip("Invert horizontal movement direction if using a mirrored or unmirrored camera setup.")]
    [SerializeField] private bool invertHorizontal = false;

    [Header("Forward / Backward Movement (Z-Axis)")]
    [Tooltip("Movement speed when leaning forward.")]
    [SerializeField] private float forwardSpeed = 5f;

    [Tooltip("Movement speed when leaning backward.")]
    [SerializeField] private float backwardSpeed = 4f;

    [Tooltip("Dead zone threshold for forward/backward lean detection. Natural movements within this range cause no movement.")]
    [SerializeField, Range(0.01f, 0.20f)] private float leanThreshold = 0.05f;

    [Tooltip("Sensitivity multiplier for lean displacement beyond the threshold.")]
    [SerializeField, Min(0.5f)] private float leanSensitivity = 2.0f;

    [Tooltip("Smoothing rate for forward/backward movement velocity.")]
    [SerializeField, Min(1f)] private float movementSmoothing = 8f;

    [Tooltip("Calibrated neutral lean value (shoulder Z minus hip Z). Auto-calibrated on start if enabled.")]
    [SerializeField] private float neutralLeanZ = 0f;

    [Tooltip("Automatically calibrate neutral standing pose when detection starts.")]
    [SerializeField] private bool autoCalibrateNeutral = true;

    [Tooltip("Number of valid pose frames required to establish neutral standing baseline.")]
    [SerializeField, Range(5, 60)] private int calibrationSampleCount = 25;

    [Tooltip("Invert forward and backward lean movement direction.")]
    [SerializeField] private bool invertForwardBackward = false;

    [Tooltip("Mode defining which direction the character moves forward.")]
    [SerializeField] private MovementDirectionMode movementDirection = MovementDirectionMode.WorldZ;

    [Tooltip("Custom forward direction in world space (used when MovementDirectionMode is Custom).")]
    [SerializeField] private Vector3 customForwardDirection = Vector3.forward;

    [Tooltip("Clamp movement on the forward/backward axis.")]
    [SerializeField] private bool clampZ = false;
    [SerializeField] private float minZ = -10f;
    [SerializeField] private float maxZ = 50f;

    [Header("Turning")]
    [Tooltip("Enable automatic turning towards the direction of horizontal travel.")]
    [SerializeField] private bool enableTurning = true;

    [Tooltip("Maximum turning angle (in degrees) when moving horizontally.")]
    [SerializeField, Range(15f, 90f)] private float maxTurnAngle = 45f;

    [Tooltip("Speed of turning interpolation.")]
    [SerializeField, Min(1f)] private float turnSpeed = 10f;

    [Header("Jump")]
    [SerializeField] private float jumpHeight = 1.6f;
    [SerializeField] private float gravity = 20f;
    [SerializeField] private float jumpCooldown = 0.35f;

    [Header("Crouch / Squat")]
    [Tooltip("Visual child to scale while crouching. Defaults to self if not set.")]
    [SerializeField] private Transform visualRoot;
    [SerializeField, Range(0.4f, 0.9f)] private float crouchScale = 0.65f;
    [SerializeField] private float crouchSpeed = 8f;

    [Header("Animation")]
    [Tooltip("Humanoid Animator component. Auto-discovered if left unassigned.")]
    [SerializeField] private Animator animator;
    [SerializeField] private string speedParameterName = "Speed";
    [SerializeField, Range(0.01f, 0.5f)] private float idleThreshold = 0.1f;
    [SerializeField, Min(1f)] private float speedSmoothRate = 8f;
    [Tooltip("Keep Idle animation playing continuously while moving (avoids jumping to missing run animation).")]
    [SerializeField] private bool keepIdleAnimation = false;

    [Header("Controls & Testing")]
    [Tooltip("Allows keyboard A/D/Arrows for lanes, Space for jump, S/Down for squat, Up/Down or I/K for forward/backward, C for calibrate.")]
    [SerializeField] private bool allowKeyboardFallback = true;

    [Header("Debug")]
    [SerializeField] private bool showHud = true;

#pragma warning disable 0649
    [Serializable]
    private class LandmarkData
    {
        public int id;
        public string name;
        public float x;
        public float y;
        public float z;
        public float visibility;
    }

    [Serializable]
    private class HandItem
    {
        public bool detected;
        public string handedness;
        public string gesture;
        public bool is_open_palm;
        public bool is_fist;
        public bool is_waving;
    }

    [Serializable]
    private class HandsPayload
    {
        public HandItem left;
        public HandItem right;
    }

    [Serializable]
    private class PoseResponse
    {
        public bool detected;
        public string state;
        public string lateral;
        public string lean;
        public bool is_squatting;
        public bool is_jumping;
        public bool calibrated;
        public Metrics metrics;
        public LandmarkData[] landmarks;
        public LandmarkData[] world_landmarks;
        public HandsPayload hands;
    }

    [Serializable]
    private class Metrics
    {
        public float avg_knee_angle;
        public float left_knee_angle;
        public float right_knee_angle;
        public float hip_y;
        public float hip_drop;
        public float body_center_x;
        public float lateral_offset;
        public float vertical_velocity;
        public float torso_lean_z;
        public float baseline_lean_z;
        public float lean_offset;
        public string lean;
    }
#pragma warning restore 0649

    private Vector3 originalVisualScale;
    private Vector3 initialForward;
    private float groundY;
    private float currentPositionZ;
    private float targetX;
    private float verticalOffset;
    private float verticalVelocity;
    private float previousPositionX;

    private float currentForwardSpeed;
    private float targetForwardSpeed;
    private float rawLeanZ;
    private float leanIntent;
    private string currentLeanState = "NEUTRAL";

    private bool detected;
    private bool previousJumpSignal;
    private bool isSquatting;
    private bool isJumping;
    private float lastJumpTime = -10f;
    private float rawBodyCenterX = 0.5f;

    private string currentState = "WAITING";
    private string currentLateral = "CENTER";

    private int speedHash;
    private int isJumpingHash;
    private int isCrouchingHash;
    private int isWavingHash;
    private int isTurningHash;
    private float currentSpeed;
    private bool isTurning;

    private bool isCalibrated;
    private readonly List<float> calibrationSamples = new List<float>();

    private HumanoidHandGestureAnimator gestureAnimator;

    private void Awake()
    {
        groundY = transform.position.y;
        currentPositionZ = transform.position.z;
        targetX = transform.position.x;
        previousPositionX = transform.position.x;

        // Auto-discover or attach gesture animator for real-time hand & arm animations (Hi, ThumbsUp, Peace, etc.)
        gestureAnimator = GetComponent<HumanoidHandGestureAnimator>();
        if (gestureAnimator == null)
        {
            gestureAnimator = gameObject.AddComponent<HumanoidHandGestureAnimator>();
        }

        // Cache the character model's actual initial forward facing direction in world space
        initialForward = transform.forward;

        if (visualRoot == null)
            visualRoot = transform;

        originalVisualScale = visualRoot.localScale;

        // Auto-discover Animator if not assigned
        if (animator == null)
        {
            animator = GetComponent<Animator>();
            if (animator == null)
                animator = GetComponentInChildren<Animator>();
        }

        // Disable root motion so script translation controls movement smoothly
        if (animator != null)
        {
            animator.applyRootMotion = false;
        }

        speedHash = Animator.StringToHash(speedParameterName);
        isJumpingHash = Animator.StringToHash("IsJumping");
        isCrouchingHash = Animator.StringToHash("IsCrouching");
        isWavingHash = Animator.StringToHash("IsWaving");
        isTurningHash = Animator.StringToHash("IsTurning");
    }

    private void Start()
    {
        StartCoroutine(PollPoseApi());
    }

    [ContextMenu("Calibrate Neutral Stand")]
    public void CalibrateNeutralStanding()
    {
        calibrationSamples.Clear();
        isCalibrated = false;
        Debug.Log("[HumanoidMotionController] Starting neutral standing calibration. Please stand straight in a comfortable position.");
    }

    private IEnumerator PollPoseApi()
    {
        while (enabled)
        {
            using (UnityWebRequest request = UnityWebRequest.Get(apiUrl))
            {
                request.timeout = 2;
                yield return request.SendWebRequest();

                if (request.result == UnityWebRequest.Result.Success)
                {
                    PoseResponse pose = null;
                    try
                    {
                        pose = JsonUtility.FromJson<PoseResponse>(request.downloadHandler.text);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning("Pose JSON error: " + ex.Message);
                    }

                    if (pose != null)
                    {
                        ProcessPose(pose);
                    }
                }
                else
                {
                    detected = false;
                }
            }

            yield return new WaitForSecondsRealtime(pollInterval);
        }
    }

    private void ProcessPose(PoseResponse pose)
    {
        detected = pose.detected;

        if (!detected)
        {
            currentState = "NO BODY";
            isSquatting = false;
            leanIntent = 0f;
            currentLeanState = "NEUTRAL";
            return;
        }

        currentState = string.IsNullOrEmpty(pose.state)
            ? "UNKNOWN"
            : pose.state.ToUpperInvariant();

        currentLateral = string.IsNullOrEmpty(pose.lateral)
            ? "CENTER"
            : pose.lateral.ToUpperInvariant();

        isSquatting = pose.is_squatting || currentState == "SQUAT";
        bool jumpSignal = pose.is_jumping || currentState == "JUMP";

        // 1. Calculate continuous horizontal offset using stable body landmark (midpoint of shoulders/hips)
        float normalizedOffset = 0f;

        if (pose.metrics != null && pose.metrics.body_center_x > 0.0001f)
        {
            rawBodyCenterX = pose.metrics.body_center_x;
            float delta = rawBodyCenterX - neutralCenterX;

            // Apply dead zone to eliminate stationary jitter
            if (Mathf.Abs(delta) > deadZone)
            {
                float sign = Mathf.Sign(delta);
                float magnitude = (Mathf.Abs(delta) - deadZone) / (0.5f - deadZone);
                normalizedOffset = sign * Mathf.Clamp01(magnitude * trackingSensitivity);
            }
        }
        else
        {
            // Discrete lateral state fallback if body_center_x metric is not present
            if (currentLateral == "LEFT" || currentState == "MOVE_LEFT") normalizedOffset = -1f;
            else if (currentLateral == "RIGHT" || currentState == "MOVE_RIGHT") normalizedOffset = 1f;
            else normalizedOffset = 0f;
        }

        if (invertHorizontal)
        {
            normalizedOffset = -normalizedOffset;
        }

        // Map normalized offset (-1..+1) to world bounds [minX, maxX]
        float halfSpan = (maxX - minX) * 0.5f;
        float centerX = (minX + maxX) * 0.5f;
        targetX = Mathf.Clamp(centerX + normalizedOffset * halfSpan, minX, maxX);

        // 2. Calculate forward / backward lean from landmarks or metrics
        bool hasLeanMeasurement = false;
        float measuredLeanZ = 0f;

        // Prefer 3D world landmarks (metric depth), then normalized landmarks, then precalculated metrics
        if (pose.world_landmarks != null && pose.world_landmarks.Length >= 25)
        {
            float shoulderZ = (pose.world_landmarks[11].z + pose.world_landmarks[12].z) * 0.5f;
            float hipZ = (pose.world_landmarks[23].z + pose.world_landmarks[24].z) * 0.5f;
            measuredLeanZ = shoulderZ - hipZ;
            hasLeanMeasurement = true;
        }
        else if (pose.landmarks != null && pose.landmarks.Length >= 25)
        {
            float shoulderZ = (pose.landmarks[11].z + pose.landmarks[12].z) * 0.5f;
            float hipZ = (pose.landmarks[23].z + pose.landmarks[24].z) * 0.5f;
            measuredLeanZ = shoulderZ - hipZ;
            hasLeanMeasurement = true;
        }
        else if (pose.metrics != null && Mathf.Abs(pose.metrics.torso_lean_z) > 0.0001f)
        {
            measuredLeanZ = pose.metrics.torso_lean_z;
            hasLeanMeasurement = true;
        }

        if (hasLeanMeasurement)
        {
            rawLeanZ = measuredLeanZ;

            // Auto-calibration: collect initial baseline standing frames
            if (autoCalibrateNeutral && !isCalibrated && !isSquatting && !jumpSignal)
            {
                calibrationSamples.Add(rawLeanZ);
                if (calibrationSamples.Count >= calibrationSampleCount)
                {
                    float sum = 0f;
                    for (int i = 0; i < calibrationSamples.Count; i++) sum += calibrationSamples[i];
                    neutralLeanZ = sum / calibrationSamples.Count;
                    isCalibrated = true;
                    Debug.Log($"[HumanoidMotionController] Neutral standing calibrated to {neutralLeanZ:F4}");
                }
            }

            // Calculate offset from neutral standing pose
            float leanDelta = rawLeanZ - neutralLeanZ;

            // In MediaPipe, leaning forward towards camera decreases shoulder Z (becomes more negative)
            if (leanDelta < -leanThreshold)
            {
                float excess = Mathf.Abs(leanDelta) - leanThreshold;
                leanIntent = Mathf.Clamp01(excess * leanSensitivity);
                currentLeanState = "FORWARD";
            }
            else if (leanDelta > leanThreshold)
            {
                float excess = leanDelta - leanThreshold;
                leanIntent = -Mathf.Clamp01(excess * leanSensitivity);
                currentLeanState = "BACKWARD";
            }
            else
            {
                leanIntent = 0f;
                currentLeanState = "NEUTRAL";
            }
        }
        else
        {
            // Fallback to discrete API state if metrics or landmarks are unavailable
            string leanStateFromApi = !string.IsNullOrEmpty(pose.lean) ? pose.lean.ToUpperInvariant() :
                                      (pose.metrics != null && !string.IsNullOrEmpty(pose.metrics.lean) ? pose.metrics.lean.ToUpperInvariant() : "");
            if (leanStateFromApi == "FORWARD" || currentState == "FORWARD")
            {
                leanIntent = 1f;
                currentLeanState = "FORWARD";
            }
            else if (leanStateFromApi == "BACKWARD" || currentState == "BACKWARD")
            {
                leanIntent = -1f;
                currentLeanState = "BACKWARD";
            }
            else
            {
                leanIntent = 0f;
                currentLeanState = "NEUTRAL";
            }
        }

        if (invertForwardBackward)
        {
            leanIntent = -leanIntent;
            if (currentLeanState == "FORWARD") currentLeanState = "BACKWARD";
            else if (currentLeanState == "BACKWARD") currentLeanState = "FORWARD";
        }

        // Trigger jump only on rising edge with cooldown
        if (jumpSignal && !previousJumpSignal)
        {
            TryJump();
        }

        previousJumpSignal = jumpSignal;

        // 3. Update real-time hand gestures (Wave/Hi, ThumbsUp, Peace, Pointing, Fist, etc.)
        if (gestureAnimator != null && pose.hands != null)
        {
            if (pose.hands.left != null && !string.IsNullOrEmpty(pose.hands.left.gesture))
            {
                gestureAnimator.SetLeftGesture(pose.hands.left.gesture);
            }
            if (pose.hands.right != null && !string.IsNullOrEmpty(pose.hands.right.gesture))
            {
                gestureAnimator.SetRightGesture(pose.hands.right.gesture);
            }
        }
    }

    private void Update()
    {
        // 1. Manual Keyboard Fallback for local testing
        HandleKeyboardInput();

        // 2. Forward / Backward Movement (Z-Axis)
        targetForwardSpeed = leanIntent > 0f ? (leanIntent * forwardSpeed) : (leanIntent * backwardSpeed);
        currentForwardSpeed = Mathf.MoveTowards(currentForwardSpeed, targetForwardSpeed, movementSmoothing * Time.deltaTime);

        Vector3 forwardDir = Vector3.forward;
        switch (movementDirection)
        {
            case MovementDirectionMode.WorldZ:
                forwardDir = Vector3.forward;
                break;
            case MovementDirectionMode.CharacterFacing:
                forwardDir = new Vector3(initialForward.x, 0f, initialForward.z).normalized;
                if (forwardDir.sqrMagnitude < 0.001f) forwardDir = Vector3.forward;
                break;
            case MovementDirectionMode.Custom:
                forwardDir = new Vector3(customForwardDirection.x, 0f, customForwardDirection.z).normalized;
                if (forwardDir.sqrMagnitude < 0.001f) forwardDir = Vector3.forward;
                break;
        }

        Vector3 forwardMove = forwardDir * (currentForwardSpeed * Time.deltaTime);
        currentPositionZ += forwardMove.z;

        if (clampZ)
        {
            currentPositionZ = Mathf.Clamp(currentPositionZ, minZ, maxZ);
        }

        // 3. Horizontal Movement along World X-Axis
        Vector3 pos = transform.position;
        pos.x = Mathf.MoveTowards(pos.x, targetX, moveSpeed * Time.deltaTime);
        pos.x = Mathf.Clamp(pos.x, minX, maxX);
        pos.z = currentPositionZ;

        // 4. Vertical Jump Simulation (strictly keeps Y grounded when not jumping)
        if (isJumping || verticalOffset > 0f)
        {
            verticalVelocity -= gravity * Time.deltaTime;
            verticalOffset += verticalVelocity * Time.deltaTime;

            if (verticalOffset <= 0f)
            {
                verticalOffset = 0f;
                verticalVelocity = 0f;
                isJumping = false;
            }
        }

        pos.y = groundY + verticalOffset;
        transform.position = pos;

        // 5. Smooth Character Turning towards direction of horizontal travel
        UpdateCharacterRotation(pos.x);

        // 6. Visual Crouch / Squat
        if (visualRoot != null)
        {
            Vector3 targetScale = originalVisualScale;
            if (isSquatting)
            {
                targetScale.y *= crouchScale;
            }

            visualRoot.localScale = Vector3.Lerp(
                visualRoot.localScale,
                targetScale,
                crouchSpeed * Time.deltaTime
            );
        }

        // 7. Update Animation State & Speed (Preserves Idle animation while moving)
        UpdateAnimationState(pos.x);

        previousPositionX = pos.x;
    }

    private void UpdateCharacterRotation(float currentX)
    {
        if (!enableTurning) return;

        // Determine horizontal movement direction and intent
        float deltaX = targetX - currentX;
        float turnRatio = Mathf.Clamp(deltaX / 0.8f, -1f, 1f);
        isTurning = Mathf.Abs(turnRatio) > 0.05f && Mathf.Abs(currentForwardSpeed) < 0.25f;

        Vector3 targetDirection;
        if (Mathf.Abs(turnRatio) > 0.05f)
        {
            // Rotate the model's actual forward vector towards the left or right direction
            float angle = turnRatio * maxTurnAngle;
            targetDirection = Quaternion.AngleAxis(angle, Vector3.up) * initialForward;
        }
        else
        {
            // Return to neutral resting forward orientation when stationary
            targetDirection = initialForward;
        }

        if (targetDirection != Vector3.zero)
        {
            Quaternion targetRotation = Quaternion.LookRotation(targetDirection, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, turnSpeed * Time.deltaTime);
        }
    }

    private void HandleKeyboardInput()
    {
        if (!allowKeyboardFallback) return;

#if ENABLE_INPUT_SYSTEM
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null) return;

        // Lateral lanes
        float hInput = 0f;
        if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed)
        {
            hInput = -1f;
        }
        else if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed)
        {
            hInput = 1f;
        }

        if (hInput < -0.1f)
        {
            targetX = minX;
        }
        else if (hInput > 0.1f)
        {
            targetX = maxX;
        }
        else if (!detected && (Mathf.Approximately(targetX, minX) || Mathf.Approximately(targetX, maxX)))
        {
            targetX = (minX + maxX) * 0.5f;
        }

        // Forward / Backward testing fallback keys (Up/Down or I/K)
        if (keyboard.upArrowKey.isPressed || keyboard.iKey.isPressed)
        {
            leanIntent = 1f;
            currentLeanState = "FORWARD (KEY)";
        }
        else if (keyboard.downArrowKey.isPressed || keyboard.kKey.isPressed)
        {
            leanIntent = -1f;
            currentLeanState = "BACKWARD (KEY)";
        }
        else if (!detected && currentLeanState.Contains("KEY"))
        {
            leanIntent = 0f;
            currentLeanState = "NEUTRAL";
        }

        // Crouch / Squat
        if (keyboard.sKey.isPressed)
        {
            isSquatting = true;
        }
        else if (!detected)
        {
            isSquatting = false;
        }

        // Jump
        if (keyboard.spaceKey.wasPressedThisFrame || keyboard.wKey.wasPressedThisFrame)
        {
            TryJump();
        }

        // Neutral standing recalibration shortcut
        if (keyboard.cKey.wasPressedThisFrame)
        {
            CalibrateNeutralStanding();
        }
#endif
    }

    public void TryJump()
    {
        if (Time.time - lastJumpTime < jumpCooldown)
            return;

        if (verticalOffset > 0.15f)
            return; // Already in air

        verticalVelocity = Mathf.Sqrt(2f * gravity * jumpHeight);
        isJumping = true;
        lastJumpTime = Time.time;
    }

    private void UpdateAnimationState(float currentX)
    {
        if (keepIdleAnimation)
        {
            // Requirement 12: Keep the Idle animation active while the character moves.
            currentSpeed = 0f;
            if (animator != null && animator.runtimeAnimatorController != null)
            {
                animator.SetFloat(speedHash, 0f);
            }
            return;
        }

        float actualSpeedX = Mathf.Abs(currentX - previousPositionX) / Mathf.Max(Time.deltaTime, 0.0001f);
        float actualSpeedZ = Mathf.Abs(currentForwardSpeed);
        float totalSpeed = actualSpeedX + actualSpeedZ;

        bool isMoving = totalSpeed > 0.08f || Mathf.Abs(targetX - currentX) > 0.05f;
        float targetSpeed = 0f;
        if (isMoving)
        {
            targetSpeed = totalSpeed > 2.2f ? 1f : 0.45f;
        }

        currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed, speedSmoothRate * Time.deltaTime);

        bool isWaving = gestureAnimator != null &&
                        (gestureAnimator.GetLeftGestureName() == "WAVE" ||
                         gestureAnimator.GetRightGestureName() == "WAVE");

        if (animator != null && animator.runtimeAnimatorController != null)
        {
            animator.SetFloat(speedHash, currentSpeed);
            animator.SetBool(isJumpingHash, isJumping);
            animator.SetBool(isCrouchingHash, isSquatting);
            animator.SetBool(isWavingHash, isWaving);
            animator.SetBool(isTurningHash, isTurning && !isMoving);
        }
    }

    private void OnGUI()
    {
        if (!showHud) return;

        GUI.Box(new Rect(10, 145, 340, 270), "HUMANOID MOTION CONTROLLER");

        GUI.Label(new Rect(20, 170, 320, 20),
            "API: " + (detected ? "CONNECTED" : "NO BODY / WAITING"));

        GUI.Label(new Rect(20, 190, 320, 20),
            $"Lateral: {currentLateral} | Body X: {rawBodyCenterX:F3} (DZ: ±{deadZone:F2})");

        GUI.Label(new Rect(20, 210, 320, 20),
            $"X Pos: {transform.position.x:F2} / Target: {targetX:F2} [{minX:F1}..{maxX:F1}]");

        GUI.Label(new Rect(20, 230, 320, 20),
            $"Lean: {currentLeanState} (Intent: {leanIntent:+0.00;-0.00;0.00})");

        GUI.Label(new Rect(20, 250, 320, 20),
            $"Lean Z: {rawLeanZ:F3} | Neutral: {neutralLeanZ:F3} (Thresh: ±{leanThreshold:F2})");

        string calibStr = isCalibrated ? "CALIBRATED" : (autoCalibrateNeutral ? $"CALIBRATING ({calibrationSamples.Count}/{calibrationSampleCount})" : "MANUAL");
        GUI.Label(new Rect(20, 270, 320, 20),
            $"Z Pos: {transform.position.z:F2} | Speed: {currentForwardSpeed:F2} m/s | [{calibStr}]");

        string animState = keepIdleAnimation ? "IDLE (ACTIVE)" : (currentSpeed > idleThreshold ? "RUN" : "IDLE");
        GUI.Label(new Rect(20, 290, 320, 20),
            $"Anim: {animState} | Jump: {(isJumping ? "JUMPING" : "GROUND")} (Y: {verticalOffset:F2}m)");

        float currentTurnAngle = Vector3.SignedAngle(initialForward, transform.forward, Vector3.up);
        GUI.Label(new Rect(20, 310, 320, 20),
            $"Turn: {currentTurnAngle:+0.0;-0.0;0.0}° {(enableTurning ? "(ON)" : "(OFF)")} | Crouch: {(isSquatting ? "YES" : "NO")}");

        string lG = gestureAnimator != null ? gestureAnimator.GetLeftGestureName() : "NONE";
        string rG = gestureAnimator != null ? gestureAnimator.GetRightGestureName() : "NONE";
        GUI.Label(new Rect(20, 330, 320, 20),
            $"Gestures: L[{lG}] | R[{rG}] (H=Hi, T=Thumb, P=Peace)");

        if (GUI.Button(new Rect(20, 355, 180, 24), "Recalibrate Neutral (C)"))
        {
            CalibrateNeutralStanding();
        }
    }
}
