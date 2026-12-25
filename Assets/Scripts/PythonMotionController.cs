
using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

public class PythonMotionController : MonoBehaviour
{
    [Header("Python API")]
    [SerializeField]
    private string apiUrl = "http://127.0.0.1:5000/api/pose";

    [SerializeField, Min(0.05f)]
    private float pollInterval = 0.1f;

    [Header("Lane Movement")]
    [SerializeField]
    private float laneDistance = 2f;

    [SerializeField]
    private float moveSpeed = 5f;

    [Header("Jump")]
    [SerializeField]
    private float jumpForce = 5f;

    [Header("Crouch")]
    [SerializeField]
    private float crouchScaleY = 0.55f;

    [SerializeField]
    private float crouchSpeed = 8f;

    [Header("Debug")]
    [SerializeField]
    private bool showDebugLogs = true;

    [Serializable]
    private class PoseResponse
    {
        public bool detected;
        public string state;
        public string lateral;
        public bool is_squatting;
        public bool is_jumping;
        public Metrics metrics;
    }

    [Serializable]
    private class Metrics
    {
        public float avg_knee_angle;
        public float hip_drop;
        public float lateral_offset;
        public float vertical_velocity;
    }

    private Rigidbody rb;
    private Vector3 originalScale;
    private float groundY;
    private float targetX;

    private string currentState = "WAITING";
    private string currentLateral = "CENTER";

    private bool previousJumpSignal;
    private bool previousSquatSignal;
    private bool apiDetected;
    private bool hasReceivedData;
    private bool grounded;

    private float nextRequestTime;
    private float lastJumpTime = -10f;
    private const float JumpCooldown = 0.35f;

    private void Awake()
    {
        rb = GetComponent<Rigidbody>();
        originalScale = transform.localScale;
        groundY = transform.position.y;
        targetX = transform.position.x;

        if (rb == null)
        {
            Debug.LogError(
                "PythonMotionController requires a Rigidbody."
            );
            enabled = false;
            return;
        }

        rb.constraints |= RigidbodyConstraints.FreezeRotationX;
        rb.constraints |= RigidbodyConstraints.FreezeRotationZ;
    }

    private void Start()
    {
        StartCoroutine(PollPoseApi());
    }

    private IEnumerator PollPoseApi()
    {
        while (enabled)
        {
            using (UnityWebRequest request =
                   UnityWebRequest.Get(apiUrl))
            {
                request.timeout = 3;
                yield return request.SendWebRequest();

                if (request.result ==
                    UnityWebRequest.Result.Success)
                {
                    PoseResponse pose = null;

                    try
                    {
                        pose = JsonUtility.FromJson<PoseResponse>(
                            request.downloadHandler.text
                        );
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning(
                            "Could not parse pose JSON: " + ex.Message
                        );
                    }

                    if (pose != null)
                    {
                        ProcessPose(pose);
                    }
                }
                else
                {
                    if (showDebugLogs)
                    {
                        Debug.LogWarning(
                            "Python API request failed: " +
                            request.error
                        );
                    }

                    apiDetected = false;
                }
            }

            yield return new WaitForSecondsRealtime(
                pollInterval
            );
        }
    }

    private void ProcessPose(PoseResponse pose)
    {
        hasReceivedData = true;
        apiDetected = pose.detected;

        if (!pose.detected)
        {
            currentState = "NO BODY";
            return;
        }

        currentState = string.IsNullOrEmpty(pose.state)
            ? "UNKNOWN"
            : pose.state.ToUpperInvariant();

        currentLateral = string.IsNullOrEmpty(pose.lateral)
            ? "CENTER"
            : pose.lateral.ToUpperInvariant();

        // Prefer the explicit Boolean signals from Python.
        bool squatSignal = pose.is_squatting ||
                           currentState == "SQUAT";

        bool jumpSignal = pose.is_jumping ||
                          currentState == "JUMP";

        // Convert left/right recognition into target lanes.
        if (currentLateral == "LEFT" ||
            currentState == "MOVE_LEFT")
        {
            targetX = -laneDistance;
        }
        else if (currentLateral == "RIGHT" ||
                 currentState == "MOVE_RIGHT")
        {
            targetX = laneDistance;
        }
        else if (currentLateral == "CENTER")
        {
            targetX = 0f;
        }

        // Trigger a jump only when the jump signal begins.
        // This avoids repeatedly jumping on every API poll.
        if (jumpSignal && !previousJumpSignal)
        {
            TryJump();
        }

        previousJumpSignal = jumpSignal;
        previousSquatSignal = squatSignal;

        if (showDebugLogs)
        {
            Debug.Log(
                $"AI: {currentState} | " +
                $"Lateral: {currentLateral} | " +
                $"Detected: {pose.detected}"
            );
        }
    }

    private void Update()
    {
        // Move smoothly toward the selected lane.
        Vector3 position = transform.position;
        position.x = Mathf.MoveTowards(
            position.x,
            targetX,
            moveSpeed * Time.deltaTime
        );
        transform.position = position;

        // Change capsule height to represent a squat.
        float targetScaleY = originalScale.y;

        if (hasReceivedData && apiDetected &&
            (previousSquatSignal ||
             currentState == "SQUAT"))
        {
            targetScaleY = crouchScaleY;
        }

        Vector3 scale = transform.localScale;
        float oldScaleY = scale.y;

        scale.y = Mathf.MoveTowards(
            scale.y,
            targetScaleY,
            crouchSpeed * Time.deltaTime
        );

        // Keep the bottom of the capsule near the floor
        // while changing its height.
        float scaleDifference = oldScaleY - scale.y;
        transform.localScale = scale;

        if (Mathf.Abs(rb.linearVelocity.y) < 0.05f)
        {
            Vector3 p = transform.position;
            p.y -= scaleDifference;
            transform.position = p;
        }
    }

    private void FixedUpdate()
    {
        if (rb == null)
            return;

        // Check whether the capsule is close to the floor.
        float rayDistance = 0.15f;

        grounded = Physics.Raycast(
            transform.position,
            Vector3.down,
            out _,
            1.0f + rayDistance
        );
    }

    private void TryJump()
    {
        if (!grounded)
            return;

        if (Time.time - lastJumpTime < JumpCooldown)
            return;

        Vector3 velocity = rb.linearVelocity;
        velocity.y = jumpForce;
        rb.linearVelocity = velocity;

        lastJumpTime = Time.time;

        if (showDebugLogs)
            Debug.Log("AI jump received — jumping!");
    }

    private void OnGUI()
    {
        GUI.Box(new Rect(10, 10, 280, 125),
            "PYTHON MOTION TRACKER");

        GUI.Label(new Rect(20, 40, 260, 22),
            "API: " + (apiDetected ? "CONNECTED" : "NO BODY / NO DATA"));

        GUI.Label(new Rect(20, 65, 260, 22),
            "State: " + currentState);

        GUI.Label(new Rect(20, 90, 260, 22),
            "Lateral: " + currentLateral);

        GUI.Label(new Rect(20, 115, 260, 22),
            "Target X: " + targetX.ToString("F1"));
    }
}
