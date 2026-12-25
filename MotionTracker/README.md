# MotionTracker: MediaPipe Holistic Landmarker API

High-performance real-time motion capture backend using Google's **MediaPipe Tasks API** (`HolisticLandmarker`). Provides full-body pose estimation, 3D hand tracking, face mesh with blendshape expressions, gesture recognition, and movement classification for **Unity 6 LTS** and interactive applications.

---

## Features

- **Full-Body Pose Tracking**: 33 pose landmarks with 3D normalized and world coordinates.
- **Movement & Gesture Classification**:
  - `STANDING`, `SQUAT`, `JUMP`, `MOVE_LEFT`, `MOVE_RIGHT`, `FORWARD` (lean), `BACKWARD` (lean).
  - Knee angle calculation, hip drop/lift velocity, lateral offset tracking, and auto-calibration.
- **3D Hands Tracking (Left & Right)**:
  - 21 landmarks per hand with individual finger extension tracking (Thumb, Index, Middle, Ring, Pinky).
  - Gesture recognition: `OPEN_PALM`, `FIST`, `POINTING`, `PEACE`, `THUMBS_UP`, `THUMBS_DOWN`, `PINCH`, `OK_SIGN`, `ROCK_ON`.
- **Face & Expression Tracking**:
  - Head rotation (Pitch, Yaw, Roll) estimated from 3D facial geometry.
  - Facial expression detection: `left_eye_blink`, `right_eye_blink`, `is_blinking`, `mouth_open`, `is_mouth_open`, `smile`, `is_smiling`.
  - ARKit-compatible face blendshape scores when supported.
- **100% Backward Compatible**: Retains all original `/api/pose` JSON fields consumed by Unity's `HumanoidMotionController`.
- **Diagnostic Endpoint**: `/api/tracking-status` for live health and detection monitoring.
- **Live Web Dashboard**: Interactive browser UI with camera selector, mirror view, live skeleton/mesh overlay, and telemetry cards.

---

## Directory Structure

```
MotionTracker/
├── models/
│   └── holistic_landmarker.task     # MediaPipe Holistic task model (~13.6MB)
├── tests/
│   └── test_holistic_tracker.py     # Unit test suite
├── app.py                           # Flask server and camera processing loop
├── motion_classifier.py             # Movement, hand gesture, and face expression classifiers
├── test_camera.py                   # Camera enumeration utility
├── start_tracker.bat                # Windows launcher batch script
├── requirements.txt                 # Python dependencies
└── README.md                        # Documentation
```

---

## Installation

### Prerequisites

- Python 3.10 to 3.13 (Python 3.13.1 verified)
- Windows 10/11
- USB Webcam or virtual camera (e.g., Iriun Webcam, OBS Virtual Camera)

### Setup Virtual Environment

```powershell
# Navigate to the project directory
cd "MotionTracker"

# Create a virtual environment (if not already created)
python -m venv .venv

# Activate the virtual environment
.\.venv\Scripts\activate

# Install dependencies
pip install -r requirements.txt
```

---

## Model Setup

The system automatically checks for `models/holistic_landmarker.task` on startup. If missing, it downloads the official Google MediaPipe Holistic Landmarker model:

- **Source URL**: `https://storage.googleapis.com/mediapipe-models/holistic_landmarker/holistic_landmarker/float16/latest/holistic_landmarker.task`
- **File size**: ~13.6 MB

---

## Running the API

### Option 1: Using the Batch Script
Double-click `start_tracker.bat` or run:
```cmd
start_tracker.bat
```

### Option 2: Running via Python
```powershell
.\.venv\Scripts\python app.py
```

The server starts on `http://127.0.0.1:5000`:
- **Web Dashboard**: `http://127.0.0.1:5000/`
- **Pose & Holistic API**: `http://127.0.0.1:5000/api/pose`
- **Diagnostics API**: `http://127.0.0.1:5000/api/tracking-status`
- **Calibrate Neutral**: `POST http://127.0.0.1:5000/api/calibrate`
- **MJPEG Video Stream**: `http://127.0.0.1:5000/video_feed?camera=0&mirror=1`

---

## API Response Documentation

### `GET /api/pose`

Returns the latest tracking telemetry. All original top-level properties are preserved for Unity `HumanoidMotionController` compatibility, alongside the new extended `body`, `hands`, and `face` objects.

```json
{
  "detected": true,
  "state": "STANDING",
  "lateral": "CENTER",
  "lean": "NEUTRAL",
  "is_squatting": false,
  "is_jumping": false,
  "calibrated": true,
  "metrics": {
    "avg_knee_angle": 172.5,
    "left_knee_angle": 173.1,
    "right_knee_angle": 171.9,
    "hip_y": 0.5892,
    "hip_drop": -0.0108,
    "body_center_x": 0.5012,
    "baseline_center_x": 0.5000,
    "lateral_offset": 0.0012,
    "lateral_velocity": 0.002,
    "vertical_velocity": -0.015,
    "torso_lean_z": -0.012,
    "baseline_lean_z": -0.010,
    "lean_offset": -0.002,
    "lean": "NEUTRAL"
  },
  "landmarks": [
    {
      "id": 0,
      "name": "NOSE",
      "x": 0.5012,
      "y": 0.2215,
      "z": -0.0450,
      "visibility": 0.998
    }
  ],
  "world_landmarks": [],
  "timestamp": 1732518400.123,

  "body": {
    "detected": true,
    "state": "STANDING",
    "landmarks": [ /* 33 normalized pose landmarks */ ],
    "world_landmarks": [ /* 33 3D metric world landmarks */ ],
    "keypoints": {
      "nose": { "id": 0, "x": 0.5012, "y": 0.2215, "z": -0.045, "visibility": 0.998 },
      "left_shoulder": { "id": 11, "x": 0.4320, "y": 0.3620, "z": -0.021, "visibility": 0.995 },
      "right_shoulder": { "id": 12, "x": 0.5710, "y": 0.3610, "z": -0.019, "visibility": 0.996 },
      "left_elbow": { "id": 13, "x": 0.3950, "y": 0.4850, "z": -0.035, "visibility": 0.985 },
      "right_elbow": { "id": 14, "x": 0.6080, "y": 0.4840, "z": -0.032, "visibility": 0.987 },
      "left_wrist": { "id": 15, "x": 0.3810, "y": 0.6120, "z": -0.048, "visibility": 0.970 },
      "right_wrist": { "id": 16, "x": 0.6220, "y": 0.6110, "z": -0.045, "visibility": 0.972 },
      "left_hip": { "id": 23, "x": 0.4450, "y": 0.5890, "z": 0.002, "visibility": 0.990 },
      "right_hip": { "id": 24, "x": 0.5550, "y": 0.5894, "z": 0.001, "visibility": 0.991 },
      "left_knee": { "id": 25, "x": 0.4410, "y": 0.7650, "z": 0.015, "visibility": 0.980 },
      "right_knee": { "id": 26, "x": 0.5590, "y": 0.7645, "z": 0.016, "visibility": 0.982 },
      "left_ankle": { "id": 27, "x": 0.4380, "y": 0.9250, "z": 0.042, "visibility": 0.960 },
      "right_ankle": { "id": 28, "x": 0.5620, "y": 0.9240, "z": 0.043, "visibility": 0.962 }
    },
    "orientation": {
      "pitch": -1.2,
      "yaw": 0.5,
      "roll": 0.2
    }
  },

  "hands": {
    "left": {
      "detected": true,
      "handedness": "left",
      "gesture": "OPEN_PALM",
      "is_open_palm": true,
      "is_fist": false,
      "fingers": {
        "thumb": { "extended": true, "tip": { "x": 0.342, "y": 0.582, "z": -0.021 } },
        "index": { "extended": true, "tip": { "x": 0.355, "y": 0.521, "z": -0.025 } },
        "middle": { "extended": true, "tip": { "x": 0.375, "y": 0.515, "z": -0.028 } },
        "ring": { "extended": true, "tip": { "x": 0.392, "y": 0.528, "z": -0.026 } },
        "pinky": { "extended": true, "tip": { "x": 0.408, "y": 0.548, "z": -0.023 } }
      },
      "landmarks": [ /* 21 normalized landmarks */ ],
      "world_landmarks": []
    },
    "right": {
      "detected": false,
      "handedness": "right",
      "gesture": "UNKNOWN",
      "is_open_palm": false,
      "is_fist": false,
      "fingers": {
        "thumb": { "extended": false, "tip": null },
        "index": { "extended": false, "tip": null },
        "middle": { "extended": false, "tip": null },
        "ring": { "extended": false, "tip": null },
        "pinky": { "extended": false, "tip": null }
      },
      "landmarks": [],
      "world_landmarks": []
    }
  },

  "face": {
    "detected": true,
    "head_rotation": {
      "pitch": -2.4,
      "yaw": 1.8,
      "roll": 0.3
    },
    "expressions": {
      "left_eye_blink": 0.05,
      "right_eye_blink": 0.04,
      "is_blinking": false,
      "mouth_open": 0.02,
      "is_mouth_open": false,
      "smile": 0.12,
      "is_smiling": false
    },
    "keypoints": {
      "nose_tip": { "id": 1, "x": 0.501, "y": 0.222, "z": -0.045 },
      "chin": { "id": 152, "x": 0.502, "y": 0.315, "z": -0.038 },
      "forehead": { "id": 10, "x": 0.501, "y": 0.145, "z": -0.028 },
      "left_eye_outer": { "id": 263, "x": 0.542, "y": 0.198, "z": -0.025 },
      "right_eye_outer": { "id": 33, "x": 0.461, "y": 0.198, "z": -0.025 },
      "mouth_left": { "id": 291, "x": 0.535, "y": 0.268, "z": -0.032 },
      "mouth_right": { "id": 61, "x": 0.467, "y": 0.268, "z": -0.032 }
    },
    "blendshapes": {
      "eyeBlinkLeft": 0.05,
      "eyeBlinkRight": 0.04,
      "jawOpen": 0.02,
      "mouthSmileLeft": 0.12,
      "mouthSmileRight": 0.12
    },
    "landmarks": [ /* 478 normalized facial landmarks */ ]
  }
}
```

---

## Landmark Indexing Reference

### 1. Body Pose Landmarks (MediaPipe Pose - 33 Points)
- `0`: Nose
- `11`: Left Shoulder, `12`: Right Shoulder
- `13`: Left Elbow, `14`: Right Elbow
- `15`: Left Wrist, `16`: Right Wrist
- `23`: Left Hip, `24`: Right Hip
- `25`: Left Knee, `26`: Right Knee
- `27`: Left Ankle, `28`: Right Ankle
- `29`: Left Heel, `30`: Right Heel
- `31`: Left Foot Index, `32`: Right Foot Index

### 2. Hand Landmarks (MediaPipe Hands - 21 Points Per Hand)
- `0`: Wrist
- `1` - `4`: Thumb (`THUMB_CMC`, `THUMB_MCP`, `THUMB_IP`, `THUMB_TIP`)
- `5` - `8`: Index Finger (`INDEX_MCP`, `INDEX_PIP`, `INDEX_DIP`, `INDEX_TIP`)
- `9` - `12`: Middle Finger (`MIDDLE_MCP`, `MIDDLE_PIP`, `MIDDLE_DIP`, `MIDDLE_TIP`)
- `13` - `16`: Ring Finger (`RING_MCP`, `RING_PIP`, `RING_DIP`, `RING_TIP`)
- `17` - `20`: Pinky Finger (`PINKY_MCP`, `PINKY_PIP`, `PINKY_DIP`, `PINKY_TIP`)

### 3. Face Key Landmarks (MediaPipe Face Mesh)
- `1`: Nose Tip
- `10`: Forehead Top
- `152`: Chin Bottom
- `33`: Right Eye Outer, `133`: Right Eye Inner, `159`: Right Eye Top, `145`: Right Eye Bottom
- `263`: Left Eye Outer, `362`: Left Eye Inner, `386`: Left Eye Top, `374`: Left Eye Bottom
- `70`: Right Eyebrow, `300`: Left Eyebrow
- `61`: Right Mouth Corner, `291`: Left Mouth Corner
- `13`: Upper Lip, `14`: Lower Lip

---

## Testing

Run the automated test suite:
```powershell
.\.venv\Scripts\python -m unittest tests/test_holistic_tracker.py -v
```

This tests:
1. Web dashboard route (`GET /`).
2. `/api/pose` JSON schema and backward compatibility contract with Unity.
3. Diagnostic endpoint (`GET /api/tracking-status`).
4. Calibration reset (`POST /api/calibrate`).
5. Body movements (`STANDING`, `SQUAT`, `JUMP`, `MOVE_LEFT`, `MOVE_RIGHT`, `FORWARD`, `BACKWARD`).
6. Hand gesture recognition (`OPEN_PALM`, `FIST`, `POINTING`, `PEACE`, `THUMBS_UP`, `THUMBS_DOWN`, `PINCH`, `OK_SIGN`, `ROCK_ON`).
7. Face expressions and head rotation calculations.
8. Missing tracking data safety.

---

## Camera Troubleshooting

- Run `python test_camera.py` to scan and list available cameras on your system.
- If using DirectShow (`CAP_DSHOW`) causes an initial delay or fails, the server automatically falls back to standard video capture.
- If the video preview in the browser shows a black screen, verify that other applications (Teams, Zoom, Discord, OBS) are not locking the camera exclusively.
- Mirror view is enabled by default to provide natural mirror movement. It can be toggled using `?mirror=0` or the checkbox on the dashboard.

---

## Performance Considerations

- **Single Camera Lock**: A threading lock guarantees that multiple simultaneous web or API consumers do not open duplicate hardware video streams.
- **Buffer Size**: `CAP_PROP_BUFFERSIZE` is locked to `1` to eliminate frame queue buffering lag.
- **Downscaling**: High-resolution webcams (e.g., 1080p or 4K) are scaled down to 960px width for fast CPU inference while preserving landmark precision.
- **Thread-Safe State**: Detection results update an in-memory dictionary under a lock, ensuring Flask HTTP request handlers (`/api/pose`) respond instantaneously (< 1ms latency) without blocking camera frames.
