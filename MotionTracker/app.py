import os
import time
import threading
import urllib.request
from typing import List, Any, Dict, Optional

import cv2
import mediapipe as mp
from mediapipe.tasks import python
from mediapipe.tasks.python import vision
from mediapipe.tasks.python.vision import (
    FaceLandmarksConnections,
    HandLandmarksConnections,
    PoseLandmarksConnections,
    drawing_styles,
    drawing_utils,
)
from flask import Flask, Response, render_template_string, request, jsonify

from motion_classifier import (
    MotionClassifier,
    LANDMARK_NAMES,
    HAND_LANDMARK_NAMES,
    FACE_KEYPOINT_INDICES,
    serialize_landmarks,
    extract_body_keypoints,
    calculate_body_orientation,
    analyze_hand,
    analyze_face,
)

app = Flask(__name__)

# Available camera indexes detected
CAMERAS = [0, 1, 2]

# Model asset settings
MODEL_FILENAME = "holistic_landmarker.task"
MODELS_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "models")
MODEL_PATH = os.path.join(MODELS_DIR, MODEL_FILENAME)
FALLBACK_MODEL_PATH = os.path.join(os.path.dirname(os.path.abspath(__file__)), MODEL_FILENAME)
MODEL_URL = "https://storage.googleapis.com/mediapipe-models/holistic_landmarker/holistic_landmarker/float16/latest/holistic_landmarker.task"


def get_model_path() -> str:
    """Return local path to the holistic landmarker model."""
    if os.path.exists(MODEL_PATH):
        return MODEL_PATH
    if os.path.exists(FALLBACK_MODEL_PATH):
        return FALLBACK_MODEL_PATH
    return MODEL_PATH


def ensure_model() -> str:
    """Ensure the holistic landmarker model file exists locally; download if missing."""
    os.makedirs(MODELS_DIR, exist_ok=True)
    target_path = get_model_path()
    if not os.path.exists(target_path):
        print(f"Downloading MediaPipe Holistic Landmarker model to {target_path}...")
        urllib.request.urlretrieve(MODEL_URL, target_path)
        print("Holistic Landmarker model downloaded successfully.")
    return target_path


# Lock for camera device access
camera_lock = threading.Lock()

# Lock and state for latest structured tracking telemetry
state_lock = threading.Lock()
classifier = MotionClassifier()

# Runtime metrics
server_stats: Dict[str, Any] = {
    "fps": 0.0,
    "active_camera": None,
    "is_streaming": False,
    "last_frame_timestamp": 0.0,
}

latest_pose_data: Dict[str, Any] = {
    # 100% Backward compatibility with original Pose API & Unity controller
    "detected": False,
    "state": "NO_BODY",
    "lateral": "CENTER",
    "lean": "NEUTRAL",
    "is_squatting": False,
    "is_jumping": False,
    "calibrated": False,
    "metrics": {},
    "landmarks": [],
    "world_landmarks": [],
    "timestamp": 0.0,

    # Extended Holistic Landmarker tracking
    "body": {
        "detected": False,
        "state": "NO_BODY",
        "landmarks": [],
        "world_landmarks": [],
        "keypoints": {},
        "orientation": {"pitch": 0.0, "yaw": 0.0, "roll": 0.0},
    },
    "hands": {
        "left": {
            "detected": False,
            "handedness": "left",
            "landmarks": [],
            "world_landmarks": [],
            "gesture": "UNKNOWN",
            "is_open_palm": False,
            "is_fist": False,
            "fingers": {
                "thumb": {"extended": False, "tip": None},
                "index": {"extended": False, "tip": None},
                "middle": {"extended": False, "tip": None},
                "ring": {"extended": False, "tip": None},
                "pinky": {"extended": False, "tip": None},
            },
        },
        "right": {
            "detected": False,
            "handedness": "right",
            "landmarks": [],
            "world_landmarks": [],
            "gesture": "UNKNOWN",
            "is_open_palm": False,
            "is_fist": False,
            "fingers": {
                "thumb": {"extended": False, "tip": None},
                "index": {"extended": False, "tip": None},
                "middle": {"extended": False, "tip": None},
                "ring": {"extended": False, "tip": None},
                "pinky": {"extended": False, "tip": None},
            },
        },
    },
    "face": {
        "detected": False,
        "landmarks": [],
        "head_rotation": {"pitch": 0.0, "yaw": 0.0, "roll": 0.0},
        "expressions": {
            "left_eye_blink": 0.0,
            "right_eye_blink": 0.0,
            "is_blinking": False,
            "mouth_open": 0.0,
            "is_mouth_open": False,
            "smile": 0.0,
            "is_smiling": False,
        },
        "keypoints": {},
        "blendshapes": {},
    },
}

PAGE = """
<!doctype html>
<html lang="en">
<head>
    <meta charset="utf-8">
    <meta name="viewport" content="width=device-width, initial-scale=1">
    <title>MediaPipe Holistic Motion Tracker</title>
    <style>
        :root {
            --bg-primary: #0f1117;
            --bg-card: #181b24;
            --bg-card-border: #272c3d;
            --accent-blue: #3b82f6;
            --accent-green: #10b981;
            --accent-yellow: #f59e0b;
            --accent-cyan: #06b6d4;
            --accent-purple: #a855f7;
            --accent-red: #ef4444;
            --text-main: #f3f4f6;
            --text-muted: #9ca3af;
        }

        * { box-sizing: border-box; }

        body {
            margin: 0;
            padding: 24px;
            background: var(--bg-primary);
            color: var(--text-main);
            font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, Helvetica, Arial, sans-serif;
        }

        .container {
            max-width: 1300px;
            margin: auto;
        }

        header {
            margin-bottom: 20px;
            text-align: center;
        }

        header h1 {
            margin: 0 0 8px 0;
            font-size: 28px;
            font-weight: 700;
            background: linear-gradient(135deg, #60a5fa, #a855f7, #34d399);
            -webkit-background-clip: text;
            -webkit-text-fill-color: transparent;
        }

        header p {
            margin: 0;
            color: var(--text-muted);
            font-size: 15px;
        }

        .controls {
            display: flex;
            flex-wrap: wrap;
            justify-content: center;
            align-items: center;
            gap: 12px;
            margin: 20px 0;
            background: var(--bg-card);
            border: 1px solid var(--bg-card-border);
            padding: 14px 20px;
            border-radius: 12px;
        }

        select, button {
            padding: 10px 16px;
            border-radius: 8px;
            font-size: 15px;
            font-weight: 500;
            transition: all 0.2s ease;
        }

        select {
            background: #232734;
            color: white;
            border: 1px solid var(--bg-card-border);
            cursor: pointer;
        }

        button {
            border: none;
            cursor: pointer;
            color: white;
        }

        .btn-primary { background: #2563eb; }
        .btn-primary:hover { background: #1d4ed8; }

        .btn-stop { background: #dc2626; }
        .btn-stop:hover { background: #b91c1c; }

        .btn-calibrate { background: #7c3aed; }
        .btn-calibrate:hover { background: #6d28d9; }

        .mirror-label {
            display: flex;
            align-items: center;
            gap: 6px;
            color: var(--text-muted);
            font-size: 14px;
            cursor: pointer;
            user-select: none;
        }

        .layout-grid {
            display: grid;
            grid-template-columns: 1.8fr 1.2fr;
            gap: 20px;
            margin-top: 16px;
        }

        @media (max-width: 960px) {
            .layout-grid { grid-template-columns: 1fr; }
        }

        .video-box {
            background: #000;
            border-radius: 14px;
            overflow: hidden;
            border: 1px solid var(--bg-card-border);
            position: relative;
            box-shadow: 0 8px 24px rgba(0,0,0,0.4);
            display: flex;
            align-items: center;
            justify-content: center;
            min-height: 480px;
        }

        #video {
            display: block;
            width: 100%;
            height: auto;
            object-fit: contain;
        }

        .telemetry-col {
            display: flex;
            flex-direction: column;
            gap: 14px;
        }

        .card {
            background: var(--bg-card);
            border: 1px solid var(--bg-card-border);
            border-radius: 12px;
            padding: 16px 20px;
        }

        .card-title {
            font-size: 13px;
            text-transform: uppercase;
            letter-spacing: 0.08em;
            color: var(--text-muted);
            margin-bottom: 8px;
            display: flex;
            justify-content: space-between;
            align-items: center;
        }

        .action-badge {
            font-size: 24px;
            font-weight: 800;
            letter-spacing: 0.04em;
            padding: 8px 14px;
            border-radius: 8px;
            text-align: center;
            background: #1f2433;
            color: #64748b;
            transition: all 0.15s ease;
            box-shadow: inset 0 0 12px rgba(0,0,0,0.3);
        }

        .badge-standing { background: rgba(16, 185, 129, 0.15); color: #34d399; border: 1px solid #059669; }
        .badge-squat { background: rgba(245, 158, 11, 0.15); color: #fbbf24; border: 1px solid #d97706; }
        .badge-jump { background: rgba(6, 182, 212, 0.15); color: #22d3ee; border: 1px solid #0891b2; }
        .badge-left { background: rgba(168, 85, 247, 0.15); color: #c084fc; border: 1px solid #9333ea; }
        .badge-right { background: rgba(168, 85, 247, 0.15); color: #c084fc; border: 1px solid #9333ea; }
        .badge-forward { background: rgba(249, 115, 22, 0.15); color: #fb923c; border: 1px solid #ea580c; }
        .badge-backward { background: rgba(236, 72, 153, 0.15); color: #f472b6; border: 1px solid #db2777; }

        .gesture-badge {
            font-size: 14px;
            font-weight: 700;
            padding: 4px 10px;
            border-radius: 6px;
            background: #232838;
            color: #93c5fd;
            display: inline-block;
        }

        .metric-row {
            display: flex;
            justify-content: space-between;
            align-items: center;
            padding: 6px 0;
            border-bottom: 1px solid rgba(255,255,255,0.06);
            font-size: 14px;
        }

        .metric-row:last-child { border-bottom: none; }

        .metric-value {
            font-family: monospace;
            font-size: 14px;
            font-weight: 600;
            color: #60a5fa;
        }

        .hands-grid {
            display: grid;
            grid-template-columns: 1fr 1fr;
            gap: 12px;
        }

        .hand-subbox {
            background: #11141d;
            border: 1px solid #232736;
            border-radius: 8px;
            padding: 10px;
        }

        .json-card {
            background: #11141c;
            border: 1px solid var(--bg-card-border);
            border-radius: 12px;
            padding: 12px;
            font-family: monospace;
            font-size: 11px;
            color: #93c5fd;
            max-height: 180px;
            overflow-y: auto;
            white-space: pre-wrap;
        }

        #status-bar {
            margin-top: 14px;
            text-align: center;
            font-size: 14px;
            color: var(--text-muted);
        }
    </style>
</head>
<body>
<div class="container">
    <header>
        <h1>MediaPipe Holistic Landmarker</h1>
        <p>Full-body Pose, 3D Hands & Face Mesh tracking pipeline for Unity 6 LTS</p>
    </header>

    <div class="controls">
        <label for="camera" style="font-size: 14px; color: var(--text-muted);">Camera:</label>
        <select id="camera">
            <option value="0">Camera 0 (Primary)</option>
            <option value="1">Camera 1</option>
            <option value="2">Camera 2</option>
        </select>

        <label class="mirror-label">
            <input type="checkbox" id="mirror" checked> Mirror View
        </label>

        <button id="start" class="btn-primary" type="button">Start Tracking</button>
        <button id="stop" class="btn-stop" type="button">Stop</button>
        <button id="calibrate" class="btn-calibrate" type="button">Calibrate Neutral</button>
    </div>

    <div class="layout-grid">
        <div class="video-box">
            <img id="video" alt="Camera feed will appear here when tracking starts">
        </div>

        <div class="telemetry-col">
            <!-- Body Action Card -->
            <div class="card">
                <div class="card-title">Body Pose & Movement</div>
                <div id="action-badge" class="action-badge">NO_BODY</div>
                <div class="metric-row" style="margin-top: 8px;">
                    <span>Lateral Position</span>
                    <span id="metric-lateral" class="metric-value">CENTER</span>
                </div>
                <div class="metric-row">
                    <span>Lean (Z-Axis)</span>
                    <span id="metric-lean" class="metric-value">NEUTRAL</span>
                </div>
                <div class="metric-row">
                    <span>Avg Knee Angle</span>
                    <span id="metric-knee" class="metric-value">-- &deg;</span>
                </div>
                <div class="metric-row">
                    <span>Calibration</span>
                    <span id="metric-calibrated" class="metric-value" style="color: #10b981;">Ready</span>
                </div>
            </div>

            <!-- Hands Tracking Card -->
            <div class="card">
                <div class="card-title">Hands Tracking (21 Landmarks/Hand)</div>
                <div class="hands-grid">
                    <div class="hand-subbox">
                        <div style="font-size: 12px; color: var(--text-muted); margin-bottom: 4px;">LEFT HAND</div>
                        <div id="left-hand-status" class="gesture-badge">NONE</div>
                        <div style="font-size: 11px; margin-top: 6px; color: #9ca3af;">
                            Open: <span id="lh-open">--</span> | Fist: <span id="lh-fist">--</span>
                        </div>
                    </div>
                    <div class="hand-subbox">
                        <div style="font-size: 12px; color: var(--text-muted); margin-bottom: 4px;">RIGHT HAND</div>
                        <div id="right-hand-status" class="gesture-badge">NONE</div>
                        <div style="font-size: 11px; margin-top: 6px; color: #9ca3af;">
                            Open: <span id="rh-open">--</span> | Fist: <span id="rh-fist">--</span>
                        </div>
                    </div>
                </div>
            </div>

            <!-- Face Tracking Card -->
            <div class="card">
                <div class="card-title">Face & Head Tracking</div>
                <div class="metric-row">
                    <span>Head Rotation [P, Y, R]</span>
                    <span id="metric-head-rot" class="metric-value">0&deg;, 0&deg;, 0&deg;</span>
                </div>
                <div class="metric-row">
                    <span>Blink (L / R)</span>
                    <span id="metric-blink" class="metric-value">-- / --</span>
                </div>
                <div class="metric-row">
                    <span>Mouth Open</span>
                    <span id="metric-mouth" class="metric-value">--</span>
                </div>
                <div class="metric-row">
                    <span>Smile</span>
                    <span id="metric-smile" class="metric-value">--</span>
                </div>
            </div>

            <!-- JSON Telemetry -->
            <div class="card">
                <div class="card-title">
                    <span>Live JSON (<a href="/api/pose" target="_blank" style="color: #60a5fa; text-decoration: none;">/api/pose</a>)</span>
                    <span id="json-toggle" style="cursor: pointer; color: var(--text-muted);">Toggle</span>
                </div>
                <div id="json-preview" class="json-card">Waiting for telemetry...</div>
            </div>
        </div>
    </div>

    <p id="status-bar">Select your camera and click Start Tracking.</p>
</div>

<script>
    const cameraSelect = document.getElementById("camera");
    const mirrorCheck = document.getElementById("mirror");
    const video = document.getElementById("video");
    const statusBar = document.getElementById("status-bar");
    const startButton = document.getElementById("start");
    const stopButton = document.getElementById("stop");
    const calibrateButton = document.getElementById("calibrate");

    const actionBadge = document.getElementById("action-badge");
    const metricLateral = document.getElementById("metric-lateral");
    const metricLean = document.getElementById("metric-lean");
    const metricKnee = document.getElementById("metric-knee");
    const metricCalibrated = document.getElementById("metric-calibrated");

    const leftHandStatus = document.getElementById("left-hand-status");
    const rightHandStatus = document.getElementById("right-hand-status");
    const lhOpen = document.getElementById("lh-open");
    const lhFist = document.getElementById("lh-fist");
    const rhOpen = document.getElementById("rh-open");
    const rhFist = document.getElementById("rh-fist");

    const metricHeadRot = document.getElementById("metric-head-rot");
    const metricBlink = document.getElementById("metric-blink");
    const metricMouth = document.getElementById("metric-mouth");
    const metricSmile = document.getElementById("metric-smile");
    const jsonPreview = document.getElementById("json-preview");

    let isTracking = false;
    let pollInterval = null;

    function updateActionBadge(state) {
        actionBadge.textContent = state;
        actionBadge.className = "action-badge";
        if (state === "STANDING") actionBadge.classList.add("badge-standing");
        else if (state === "SQUAT") actionBadge.classList.add("badge-squat");
        else if (state === "JUMP") actionBadge.classList.add("badge-jump");
        else if (state === "MOVE_LEFT") actionBadge.classList.add("badge-left");
        else if (state === "MOVE_RIGHT") actionBadge.classList.add("badge-right");
        else if (state === "FORWARD") actionBadge.classList.add("badge-forward");
        else if (state === "BACKWARD") actionBadge.classList.add("badge-backward");
    }

    async function pollTelemetry() {
        if (!isTracking) return;
        try {
            const res = await fetch("/api/pose");
            if (!res.ok) return;
            const data = await res.json();

            if (data.detected) {
                updateActionBadge(data.state);
                metricLateral.textContent = data.lateral;
                metricLean.textContent = data.lean || "NEUTRAL";
                if (data.metrics && data.metrics.avg_knee_angle !== undefined) {
                    metricKnee.textContent = data.metrics.avg_knee_angle + "°";
                }
                metricCalibrated.textContent = data.calibrated ? "Calibrated" : "Auto-calibrating...";
                metricCalibrated.style.color = data.calibrated ? "#10b981" : "#f59e0b";
            } else {
                updateActionBadge("NO_BODY");
            }

            // Hands telemetry
            if (data.hands) {
                if (data.hands.left && data.hands.left.detected) {
                    leftHandStatus.textContent = data.hands.left.gesture;
                    lhOpen.textContent = data.hands.left.is_open_palm ? "YES" : "NO";
                    lhFist.textContent = data.hands.left.is_fist ? "YES" : "NO";
                } else {
                    leftHandStatus.textContent = "NONE";
                    lhOpen.textContent = "--";
                    lhFist.textContent = "--";
                }

                if (data.hands.right && data.hands.right.detected) {
                    rightHandStatus.textContent = data.hands.right.gesture;
                    rhOpen.textContent = data.hands.right.is_open_palm ? "YES" : "NO";
                    rhFist.textContent = data.hands.right.is_fist ? "YES" : "NO";
                } else {
                    rightHandStatus.textContent = "NONE";
                    rhOpen.textContent = "--";
                    rhFist.textContent = "--";
                }
            }

            // Face telemetry
            if (data.face && data.face.detected) {
                const rot = data.face.head_rotation || {};
                metricHeadRot.textContent = (rot.pitch || 0) + "°, " + (rot.yaw || 0) + "°, " + (rot.roll || 0) + "°";
                const exp = data.face.expressions || {};
                metricBlink.textContent = (exp.left_eye_blink || 0) + " / " + (exp.right_eye_blink || 0);
                metricMouth.textContent = exp.is_mouth_open ? "OPEN (" + exp.mouth_open + ")" : exp.mouth_open;
                metricSmile.textContent = exp.is_smiling ? "SMILING (" + exp.smile + ")" : exp.smile;
            } else {
                metricHeadRot.textContent = "--";
                metricBlink.textContent = "-- / --";
                metricMouth.textContent = "--";
                metricSmile.textContent = "--";
            }

            // Compact JSON preview
            const previewData = {
                state: data.state,
                lateral: data.lateral,
                lean: data.lean,
                hands: {
                    left: data.hands ? data.hands.left.gesture : "NONE",
                    right: data.hands ? data.hands.right.gesture : "NONE",
                },
                face: data.face ? {
                    detected: data.face.detected,
                    head_rotation: data.face.head_rotation,
                    expressions: data.face.expressions,
                } : null,
            };
            jsonPreview.textContent = JSON.stringify(previewData, null, 2);
        } catch (e) {
            // Transient fetch error handling
        }
    }

    function startTracking() {
        const index = cameraSelect.value;
        const mirror = mirrorCheck.checked ? "1" : "0";

        statusBar.textContent = "Connecting to camera " + index + "...";
        video.src = "/video_feed?camera=" + index + "&mirror=" + mirror + "&t=" + Date.now();
        isTracking = true;

        if (pollInterval) clearInterval(pollInterval);
        pollInterval = setInterval(pollTelemetry, 100);
    }

    startButton.addEventListener("click", startTracking);

    stopButton.addEventListener("click", () => {
        video.removeAttribute("src");
        video.src = "";
        isTracking = false;
        if (pollInterval) clearInterval(pollInterval);
        updateActionBadge("STOPPED");
        statusBar.textContent = "Tracking stopped.";
    });

    calibrateButton.addEventListener("click", async () => {
        try {
            statusBar.textContent = "Recalibrating neutral position...";
            await fetch("/api/calibrate", { method: "POST" });
            statusBar.textContent = "Calibration reset. Stand straight facing camera.";
        } catch (err) {
            statusBar.textContent = "Calibration request failed.";
        }
    });

    video.addEventListener("load", () => {
        statusBar.textContent = "Streaming live MediaPipe Holistic tracking. Stand in view.";
    });

    video.addEventListener("error", () => {
        if (isTracking) {
            statusBar.textContent = "Stream connection interrupted. Check server terminal.";
        }
    });

    document.getElementById("json-toggle").addEventListener("click", () => {
        jsonPreview.style.display = jsonPreview.style.display === "none" ? "block" : "none";
    });
</script>
</body>
</html>
"""


def generate_frames(camera_index: int, mirror: bool = True):
    """
    Main camera capture and MediaPipe Holistic Landmarker processing loop.
    Extracts body pose, 3D hands, and face landmarks, updating thread-safe state.
    """
    camera = None
    detector = None

    try:
        model_path = ensure_model()

        base_options = python.BaseOptions(model_asset_path=model_path)
        options = vision.HolisticLandmarkerOptions(
            base_options=base_options,
            running_mode=vision.RunningMode.IMAGE,
            min_pose_detection_confidence=0.5,
            min_face_detection_confidence=0.5,
            min_hand_landmarks_confidence=0.5,
            output_face_blendshapes=True,
        )

        with camera_lock:
            camera = cv2.VideoCapture(camera_index, cv2.CAP_DSHOW)
            if not camera.isOpened():
                # Fallback without DSHOW if direct show fails
                camera = cv2.VideoCapture(camera_index)

            if not camera.isOpened():
                print(f"ERROR: Cannot open camera {camera_index}")
                return

            camera.set(cv2.CAP_PROP_BUFFERSIZE, 1)
            print(f"Camera {camera_index} opened successfully.")

            detector = vision.HolisticLandmarker.create_from_options(options)

            # Drawing styles for visual HUD overlay
            pose_style = drawing_styles.get_default_pose_landmarks_style()
            hand_style = drawing_styles.get_default_hand_landmarks_style()
            hand_conn_style = drawing_styles.get_default_hand_connections_style()
            face_contours_style = drawing_styles.get_default_face_mesh_contours_style()

            previous_time = time.perf_counter()
            fps = 0.0

            with state_lock:
                server_stats["is_streaming"] = True
                server_stats["active_camera"] = camera_index

            while True:
                success, frame = camera.read()
                if not success or frame is None:
                    print(f"ERROR: Failed to read frame from camera {camera_index}")
                    break

                # Mirror horizontally if requested for natural mirror interaction
                if mirror:
                    frame = cv2.flip(frame, 1)

                height, width = frame.shape[:2]
                if width > 960:
                    frame = cv2.resize(frame, (960, int(height * 960 / width)))

                rgb = cv2.cvtColor(frame, cv2.COLOR_BGR2RGB)
                mp_image = mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb)

                # Execute MediaPipe Holistic detection
                result = detector.detect(mp_image)

                # -------------------------------------------------------------
                # 1. Body Pose Processing
                # -------------------------------------------------------------
                body_detected = bool(result.pose_landmarks and len(result.pose_landmarks) > 0)
                if body_detected:
                    motion_info = classifier.update(result.pose_landmarks)
                    body_kp = extract_body_keypoints(result.pose_landmarks)
                    body_orient = calculate_body_orientation(result.pose_landmarks)

                    norm_landmarks = serialize_landmarks(result.pose_landmarks, LANDMARK_NAMES)
                    world_landmarks = (
                        serialize_landmarks(result.pose_world_landmarks, LANDMARK_NAMES)
                        if (result.pose_world_landmarks and len(result.pose_world_landmarks) > 0)
                        else []
                    )

                    # Draw pose skeleton on frame
                    drawing_utils.draw_landmarks(
                        frame,
                        result.pose_landmarks,
                        PoseLandmarksConnections.POSE_LANDMARKS,
                        landmark_drawing_spec=pose_style,
                    )
                else:
                    motion_info = classifier.update([])
                    body_kp = {}
                    body_orient = {"pitch": 0.0, "yaw": 0.0, "roll": 0.0}
                    norm_landmarks = []
                    world_landmarks = []

                # -------------------------------------------------------------
                # 2. Hands Tracking & Gestures Processing
                # -------------------------------------------------------------
                # Note: In a mirrored view, MediaPipe left_hand refers to subject's left hand
                left_hand_info = analyze_hand(
                    result.left_hand_landmarks,
                    handedness="left",
                    world_landmarks=result.left_hand_world_landmarks,
                )
                right_hand_info = analyze_hand(
                    result.right_hand_landmarks,
                    handedness="right",
                    world_landmarks=result.right_hand_world_landmarks,
                )

                if left_hand_info["detected"]:
                    drawing_utils.draw_landmarks(
                        frame,
                        result.left_hand_landmarks,
                        HandLandmarksConnections.HAND_CONNECTIONS,
                        hand_style,
                        hand_conn_style,
                    )

                if right_hand_info["detected"]:
                    drawing_utils.draw_landmarks(
                        frame,
                        result.right_hand_landmarks,
                        HandLandmarksConnections.HAND_CONNECTIONS,
                        hand_style,
                        hand_conn_style,
                    )

                # -------------------------------------------------------------
                # 3. Face Mesh, Head Rotation & Expressions Processing
                # -------------------------------------------------------------
                face_info = analyze_face(
                    result.face_landmarks,
                    blendshapes=result.face_blendshapes,
                )

                if face_info["detected"]:
                    drawing_utils.draw_landmarks(
                        frame,
                        result.face_landmarks,
                        FaceLandmarksConnections.FACE_LANDMARKS_CONTOURS,
                        landmark_drawing_spec=None,
                        connection_drawing_spec=face_contours_style,
                    )

                # -------------------------------------------------------------
                # 4. Update Thread-Safe Global State
                # -------------------------------------------------------------
                now_ts = time.time()
                with state_lock:
                    latest_pose_data.update({
                        # 100% Backward compatibility for Unity HumanoidMotionController
                        "detected": body_detected,
                        "state": motion_info["state"],
                        "lateral": motion_info["lateral"],
                        "lean": motion_info.get("lean", "NEUTRAL"),
                        "is_squatting": motion_info["is_squatting"],
                        "is_jumping": motion_info["is_jumping"],
                        "calibrated": motion_info["calibrated"],
                        "metrics": motion_info["metrics"],
                        "landmarks": norm_landmarks,
                        "world_landmarks": world_landmarks,
                        "timestamp": now_ts,

                        # Extended Holistic Landmarker tracking
                        "body": {
                            "detected": body_detected,
                            "state": motion_info["state"],
                            "landmarks": norm_landmarks,
                            "world_landmarks": world_landmarks,
                            "keypoints": body_kp,
                            "orientation": body_orient,
                        },
                        "hands": {
                            "left": left_hand_info,
                            "right": right_hand_info,
                        },
                        "face": face_info,
                    })

                # -------------------------------------------------------------
                # 5. FPS & HUD Overlay on Video
                # -------------------------------------------------------------
                perf_now = time.perf_counter()
                elapsed = perf_now - previous_time
                previous_time = perf_now
                if elapsed > 0:
                    current_fps = 1.0 / elapsed
                    fps = current_fps if fps == 0 else (0.8 * fps + 0.2 * current_fps)

                with state_lock:
                    server_stats["fps"] = round(fps, 1)
                    server_stats["last_frame_timestamp"] = now_ts

                # Color coding based on body action
                action_state = motion_info["state"]
                color_map = {
                    "STANDING": (0, 255, 0),       # Green
                    "SQUAT": (0, 215, 255),        # Amber
                    "JUMP": (255, 255, 0),         # Cyan
                    "MOVE_LEFT": (255, 0, 255),    # Magenta
                    "MOVE_RIGHT": (255, 0, 255),   # Magenta
                    "FORWARD": (0, 165, 255),      # Orange
                    "BACKWARD": (255, 105, 180),   # Pink
                    "NO_BODY": (100, 100, 100),
                }
                color = color_map.get(action_state, (0, 255, 0))

                # Primary Action Status Text
                cv2.putText(
                    frame,
                    f"ACTION: {action_state}",
                    (20, 32),
                    cv2.FONT_HERSHEY_SIMPLEX,
                    0.75,
                    color,
                    2,
                )

                # Secondary Holistic Status Text: Hands & Face
                lh_g = left_hand_info["gesture"] if left_hand_info["detected"] else "--"
                rh_g = right_hand_info["gesture"] if right_hand_info["detected"] else "--"
                face_st = "TRACKED" if face_info["detected"] else "--"
                hud_line2 = f"Hands: L[{lh_g}] R[{rh_g}] | Face: {face_st} | FPS: {fps:.1f}"

                cv2.putText(
                    frame,
                    hud_line2,
                    (20, 60),
                    cv2.FONT_HERSHEY_SIMPLEX,
                    0.52,
                    (230, 230, 230),
                    1,
                )

                # JPEG encode & stream frame
                ok, buffer = cv2.imencode(
                    ".jpg",
                    frame,
                    [cv2.IMWRITE_JPEG_QUALITY, 80],
                )
                if not ok:
                    continue

                yield (
                    b"--frame\r\n"
                    b"Content-Type: image/jpeg\r\n\r\n"
                    + buffer.tobytes()
                    + b"\r\n"
                )

    except GeneratorExit:
        pass
    except RuntimeError as e:
        if "cannot schedule new futures after shutdown" not in str(e):
            app.logger.exception(f"Tracking error on camera {camera_index}")
    except Exception:
        app.logger.exception(f"Tracking error on camera {camera_index}")
    finally:
        with state_lock:
            server_stats["is_streaming"] = False
            server_stats["active_camera"] = None
        if detector is not None:
            try:
                detector.close()
            except Exception:
                pass
        if camera is not None:
            camera.release()
            print(f"Camera {camera_index} released.")


@app.route("/")
def index():
    """Web visualization dashboard for real-time monitoring."""
    return render_template_string(PAGE)


@app.route("/video_feed")
def video_feed():
    """MJPEG streaming endpoint with live video and skeleton/mesh overlay."""
    raw_index = request.args.get("camera", "0")
    raw_mirror = request.args.get("mirror", "1")
    mirror = (raw_mirror == "1")

    try:
        camera_index = int(raw_index)
    except ValueError:
        return "Invalid camera index", 400

    if camera_index not in CAMERAS:
        return "Camera not available in the configured list", 400

    return Response(
        generate_frames(camera_index, mirror=mirror),
        mimetype="multipart/x-mixed-replace; boundary=frame",
        headers={"Cache-Control": "no-store"},
    )


@app.route("/api/pose", methods=["GET"])
def get_pose():
    """
    Primary API endpoint returning:
    - 100% backward compatible pose landmarks and movement classifications.
    - Extended MediaPipe Holistic data: body keypoints/orientation, left & right hand landmarks/gestures, face landmarks/expressions.
    """
    with state_lock:
        response = jsonify(latest_pose_data)
        response.headers.add("Access-Control-Allow-Origin", "*")
        return response


@app.route("/api/tracking-status", methods=["GET"])
def tracking_status():
    """Diagnostic endpoint to inspect tracker health, model info, and detection states."""
    with state_lock:
        status_info = {
            "status": "online",
            "model": MODEL_FILENAME,
            "streaming": server_stats["is_streaming"],
            "active_camera": server_stats["active_camera"],
            "fps": server_stats["fps"],
            "detections": {
                "body": latest_pose_data["detected"],
                "left_hand": latest_pose_data["hands"]["left"]["detected"],
                "right_hand": latest_pose_data["hands"]["right"]["detected"],
                "face": latest_pose_data["face"]["detected"],
            },
            "body_state": latest_pose_data["state"],
            "gestures": {
                "left_hand": latest_pose_data["hands"]["left"]["gesture"],
                "right_hand": latest_pose_data["hands"]["right"]["gesture"],
            },
            "face_summary": {
                "is_blinking": latest_pose_data["face"]["expressions"]["is_blinking"],
                "is_mouth_open": latest_pose_data["face"]["expressions"]["is_mouth_open"],
                "is_smiling": latest_pose_data["face"]["expressions"]["is_smiling"],
            },
            "timestamp": time.time(),
        }
        response = jsonify(status_info)
        response.headers.add("Access-Control-Allow-Origin", "*")
        return response


@app.route("/api/calibrate", methods=["POST"])
def calibrate_pose():
    """Resets the neutral baseline calibration for center and height."""
    classifier.reset_calibration()
    response = jsonify({"status": "ok", "message": "Baseline calibration reset"})
    response.headers.add("Access-Control-Allow-Origin", "*")
    return response


if __name__ == "__main__":
    print("=" * 60)
    print("MediaPipe Holistic Motion Tracker Server starting...")
    print("Open Web Dashboard at: http://127.0.0.1:5000")
    print("Pose API endpoint at:   http://127.0.0.1:5000/api/pose")
    print("Diagnostics endpoint:   http://127.0.0.1:5000/api/tracking-status")
    print("=" * 60)
    app.run(
        host="127.0.0.1",
        port=5000,
        threaded=True,
        debug=False,
    )
