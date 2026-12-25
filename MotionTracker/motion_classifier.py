import time
import math
from collections import deque
from typing import Dict, Any, List, Optional


# ==============================================================================
# Landmark Index Reference
# ==============================================================================

# MediaPipe Pose (33 Landmarks)
LANDMARK_NAMES = [
    "NOSE", "LEFT_EYE_INNER", "LEFT_EYE", "LEFT_EYE_OUTER",
    "RIGHT_EYE_INNER", "RIGHT_EYE", "RIGHT_EYE_OUTER",
    "LEFT_EAR", "RIGHT_EAR", "MOUTH_LEFT", "MOUTH_RIGHT",
    "LEFT_SHOULDER", "RIGHT_SHOULDER",
    "LEFT_ELBOW", "RIGHT_ELBOW",
    "LEFT_WRIST", "RIGHT_WRIST",
    "LEFT_PINKY", "RIGHT_PINKY",
    "LEFT_INDEX", "RIGHT_INDEX",
    "LEFT_THUMB", "RIGHT_THUMB",
    "LEFT_HIP", "RIGHT_HIP",
    "LEFT_KNEE", "RIGHT_KNEE",
    "LEFT_ANKLE", "RIGHT_ANKLE",
    "LEFT_HEEL", "RIGHT_HEEL",
    "LEFT_FOOT_INDEX", "RIGHT_FOOT_INDEX"
]

# MediaPipe Hands (21 Landmarks per hand)
HAND_LANDMARK_NAMES = [
    "WRIST",
    "THUMB_CMC", "THUMB_MCP", "THUMB_IP", "THUMB_TIP",
    "INDEX_FINGER_MCP", "INDEX_FINGER_PIP", "INDEX_FINGER_DIP", "INDEX_FINGER_TIP",
    "MIDDLE_FINGER_MCP", "MIDDLE_FINGER_PIP", "MIDDLE_FINGER_DIP", "MIDDLE_FINGER_TIP",
    "RING_FINGER_MCP", "RING_FINGER_PIP", "RING_FINGER_DIP", "RING_FINGER_TIP",
    "PINKY_MCP", "PINKY_PIP", "PINKY_DIP", "PINKY_TIP"
]

# MediaPipe Face Key Landmark Indices
FACE_KEYPOINT_INDICES = {
    "nose_tip": 1,
    "forehead": 10,
    "chin": 152,
    "right_eye_outer": 33,
    "right_eye_inner": 133,
    "right_eye_top": 159,
    "right_eye_bottom": 145,
    "left_eye_outer": 263,
    "left_eye_inner": 362,
    "left_eye_top": 386,
    "left_eye_bottom": 374,
    "right_eyebrow": 70,
    "left_eyebrow": 300,
    "mouth_right": 61,
    "mouth_left": 291,
    "upper_lip": 13,
    "lower_lip": 14,
}


def calculate_angle(a, b, c) -> float:
    """Calculate angle (in degrees) at vertex b given points a, b, c."""
    radians = math.atan2(c[1] - b[1], c[0] - b[0]) - math.atan2(a[1] - b[1], a[0] - b[0])
    angle = abs(radians * 180.0 / math.pi)
    if angle > 180.0:
        angle = 360.0 - angle
    return angle


def dist_3d(p1: Any, p2: Any) -> float:
    """Euclidean 3D distance between two landmarks with .x, .y, .z attributes."""
    x1, y1, z1 = float(p1.x), float(p1.y), float(getattr(p1, "z", 0.0) or 0.0)
    x2, y2, z2 = float(p2.x), float(p2.y), float(getattr(p2, "z", 0.0) or 0.0)
    return math.sqrt((x1 - x2) ** 2 + (y1 - y2) ** 2 + (z1 - z2) ** 2)


def serialize_landmarks(
    landmark_list: Optional[List[Any]],
    names: Optional[List[str]] = None
) -> List[Dict[str, Any]]:
    """Convert MediaPipe landmark objects into serializable JSON dictionaries."""
    if not landmark_list:
        return []
    serialized = []
    for idx, lm in enumerate(landmark_list):
        name = (names[idx] if (names and idx < len(names)) else f"LANDMARK_{idx}")
        serialized.append({
            "id": idx,
            "name": name,
            "x": round(float(lm.x), 4),
            "y": round(float(lm.y), 4),
            "z": round(float(getattr(lm, "z", 0.0) or 0.0), 4),
            "visibility": round(float(getattr(lm, "visibility", 1.0) or 1.0), 3),
        })
    return serialized


# ==============================================================================
# Body Pose Keypoints & Orientation
# ==============================================================================

def extract_body_keypoints(landmarks: List[Any]) -> Dict[str, Any]:
    """Extract named keypoints from 33 body pose landmarks."""
    if not landmarks or len(landmarks) < 33:
        return {}
    keypoint_map = {
        "nose": 0,
        "left_shoulder": 11, "right_shoulder": 12,
        "left_elbow": 13, "right_elbow": 14,
        "left_wrist": 15, "right_wrist": 16,
        "left_hip": 23, "right_hip": 24,
        "left_knee": 25, "right_knee": 26,
        "left_ankle": 27, "right_ankle": 28,
    }
    keypoints = {}
    for name, idx in keypoint_map.items():
        lm = landmarks[idx]
        keypoints[name] = {
            "id": idx,
            "x": round(float(lm.x), 4),
            "y": round(float(lm.y), 4),
            "z": round(float(getattr(lm, "z", 0.0) or 0.0), 4),
            "visibility": round(float(getattr(lm, "visibility", 1.0) or 1.0), 3),
        }
    return keypoints


def calculate_body_orientation(landmarks: List[Any]) -> Dict[str, float]:
    """Calculate body orientation (pitch, yaw, roll) in degrees."""
    if not landmarks or len(landmarks) < 33:
        return {"pitch": 0.0, "yaw": 0.0, "roll": 0.0}

    ls = landmarks[11]  # Left shoulder
    rs = landmarks[12]  # Right shoulder
    lh = landmarks[23]  # Left hip
    rh = landmarks[24]  # Right hip

    # Roll: shoulder line angle in screen plane
    dx_s = float(rs.x - ls.x)
    dy_s = float(rs.y - ls.y)
    roll = math.degrees(math.atan2(dy_s, dx_s))

    # Yaw: shoulder depth difference vs shoulder width
    dz_s = float(getattr(rs, "z", 0.0) or 0.0) - float(getattr(ls, "z", 0.0) or 0.0)
    dist_s = math.hypot(dx_s, dy_s) + 1e-6
    yaw = math.degrees(math.atan2(dz_s, dist_s))

    # Pitch: torso tilt (shoulder center to hip center in Y/Z plane)
    sc_y = (ls.y + rs.y) / 2.0
    hc_y = (lh.y + rh.y) / 2.0
    sc_z = (float(getattr(ls, "z", 0.0) or 0.0) + float(getattr(rs, "z", 0.0) or 0.0)) / 2.0
    hc_z = (float(getattr(lh, "z", 0.0) or 0.0) + float(getattr(rh, "z", 0.0) or 0.0)) / 2.0

    dy_torso = float(sc_y - hc_y)
    dz_torso = float(sc_z - hc_z)
    pitch = math.degrees(math.atan2(dz_torso, abs(dy_torso) + 1e-6))

    return {
        "pitch": round(pitch, 1),
        "yaw": round(yaw, 1),
        "roll": round(roll, 1),
    }


# ==============================================================================
# Hand Tracking & Gesture Detection
# ==============================================================================

def analyze_hand(
    landmarks: Optional[List[Any]],
    handedness: str = "left",
    world_landmarks: Optional[List[Any]] = None
) -> Dict[str, Any]:
    """
    Analyze 21 hand landmarks for finger extension and recognize gestures:
    OPEN_PALM, FIST, POINTING, PEACE, THUMBS_UP, THUMBS_DOWN, PINCH, OK_SIGN, ROCK_ON.
    """
    if not landmarks or len(landmarks) < 21:
        return {
            "detected": False,
            "handedness": handedness,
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
        }

    wrist = landmarks[0]
    pinky_mcp = landmarks[17]

    tips = {"thumb": 4, "index": 8, "middle": 12, "ring": 16, "pinky": 20}
    pips = {"thumb": 3, "index": 6, "middle": 10, "ring": 14, "pinky": 18}
    mcps = {"thumb": 2, "index": 5, "middle": 9, "ring": 13, "pinky": 17}

    fingers = {}
    for name in ["thumb", "index", "middle", "ring", "pinky"]:
        tip = landmarks[tips[name]]
        pip = landmarks[pips[name]]
        mcp = landmarks[mcps[name]]

        if name == "thumb":
            # Thumb extends away from palm / pinky MCP and wrist
            is_ext = (
                dist_3d(tip, pinky_mcp) > dist_3d(pip, pinky_mcp) * 1.15
                and dist_3d(tip, wrist) > dist_3d(mcp, wrist) * 1.05
            )
        else:
            # Other fingers extend when tip distance from wrist exceeds PIP distance
            is_ext = (
                dist_3d(tip, wrist) > dist_3d(pip, wrist) * 1.12
                and dist_3d(tip, mcp) > dist_3d(pip, mcp) * 1.05
            )

        fingers[name] = {
            "extended": bool(is_ext),
            "tip": {
                "x": round(float(tip.x), 4),
                "y": round(float(tip.y), 4),
                "z": round(float(getattr(tip, "z", 0.0) or 0.0), 4),
            },
        }

    idx_ext = fingers["index"]["extended"]
    mid_ext = fingers["middle"]["extended"]
    rng_ext = fingers["ring"]["extended"]
    pnk_ext = fingers["pinky"]["extended"]
    thb_ext = fingers["thumb"]["extended"]

    pinch_distance = dist_3d(landmarks[4], landmarks[8])
    is_pinch = pinch_distance < 0.065

    is_open = idx_ext and mid_ext and rng_ext and pnk_ext
    is_fist = not idx_ext and not mid_ext and not rng_ext and not pnk_ext and not thb_ext
    is_waving = False

    # Gesture decision tree
    if is_fist:
        gesture = "FIST"
    elif is_pinch and mid_ext and rng_ext and pnk_ext:
        gesture = "OK_SIGN"
    elif is_pinch:
        gesture = "PINCH"
    elif thb_ext and not idx_ext and not mid_ext and not rng_ext and not pnk_ext:
        # Check thumb direction in camera frame (y goes down)
        gesture = "THUMBS_UP" if landmarks[4].y < landmarks[2].y else "THUMBS_DOWN"
    elif idx_ext and not mid_ext and not rng_ext and not pnk_ext:
        gesture = "POINTING"
    elif idx_ext and mid_ext and not rng_ext and not pnk_ext:
        gesture = "PEACE"
    elif idx_ext and pnk_ext and not mid_ext and not rng_ext:
        gesture = "ROCK_ON"
    elif is_open:
        # If open hand is raised in upper area of view (wrist y < 0.60), classify as waving to say 'Hii!'
        if float(landmarks[0].y) < 0.60:
            gesture = "WAVE"
            is_waving = True
        else:
            gesture = "OPEN_PALM"
    else:
        gesture = "UNKNOWN"

    norm_lm = serialize_landmarks(landmarks, HAND_LANDMARK_NAMES)
    world_lm = serialize_landmarks(world_landmarks, HAND_LANDMARK_NAMES) if world_landmarks else []

    return {
        "detected": True,
        "handedness": handedness,
        "gesture": gesture,
        "is_open_palm": is_open,
        "is_fist": is_fist,
        "is_waving": is_waving,
        "fingers": fingers,
        "landmarks": norm_lm,
        "world_landmarks": world_lm,
    }


# ==============================================================================
# Face Tracking, Head Rotation & Expressions
# ==============================================================================

def analyze_face(
    landmarks: Optional[List[Any]],
    blendshapes: Optional[List[Any]] = None
) -> Dict[str, Any]:
    """
    Analyze facial landmarks and blendshapes:
    - Head rotation: pitch, yaw, roll
    - Expressions: left_eye_blink, right_eye_blink, mouth_open, smile
    - Named keypoints
    """
    if not landmarks or len(landmarks) < 468:
        return {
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
        }

    # Extract key facial landmarks
    kp = {}
    for name, idx in FACE_KEYPOINT_INDICES.items():
        if idx < len(landmarks):
            lm = landmarks[idx]
            kp[name] = {
                "id": idx,
                "x": round(float(lm.x), 4),
                "y": round(float(lm.y), 4),
                "z": round(float(getattr(lm, "z", 0.0) or 0.0), 4),
            }

    # 1. Head Rotation (Roll, Yaw, Pitch)
    re_outer = landmarks[33]
    le_outer = landmarks[263]
    nose = landmarks[1]
    forehead = landmarks[10]
    chin = landmarks[152]

    # Roll (eye tilt angle)
    dx_eyes = float(le_outer.x - re_outer.x)
    dy_eyes = float(le_outer.y - re_outer.y)
    roll = math.degrees(math.atan2(dy_eyes, dx_eyes))

    # Yaw (nose displacement from eye midpoint)
    eye_mid_x = (float(re_outer.x) + float(le_outer.x)) / 2.0
    eye_dist = math.hypot(dx_eyes, dy_eyes) + 1e-6
    yaw_ratio = (float(nose.x) - eye_mid_x) / (eye_dist * 0.5)
    yaw = math.degrees(math.atan2(yaw_ratio, 1.0)) * 1.5
    yaw = max(-90.0, min(90.0, yaw))

    # Pitch (nose height between forehead and chin)
    face_h = math.hypot(float(chin.x - forehead.x), float(chin.y - forehead.y)) + 1e-6
    nose_dist_top = math.hypot(float(nose.x - forehead.x), float(nose.y - forehead.y))
    nose_ratio = nose_dist_top / face_h
    pitch = (nose_ratio - 0.58) * 120.0
    pitch = max(-90.0, min(90.0, pitch))

    head_rotation = {
        "pitch": round(pitch, 1),
        "yaw": round(yaw, 1),
        "roll": round(roll, 1),
    }

    # 2. Facial Expressions
    # Try using blendshapes first if available
    bs_map = {}
    if blendshapes:
        for cat in blendshapes:
            name = getattr(cat, "category_name", None) or getattr(cat, "display_name", "")
            score = getattr(cat, "score", 0.0)
            if name:
                bs_map[name] = float(score)

    left_blink = bs_map.get("eyeBlinkLeft")
    right_blink = bs_map.get("eyeBlinkRight")
    mouth_open = bs_map.get("jawOpen")
    smile_l = bs_map.get("mouthSmileLeft")
    smile_r = bs_map.get("mouthSmileRight")
    smile = (smile_l + smile_r) / 2.0 if (smile_l is not None and smile_r is not None) else None

    # Fallback to geometry if blendshapes are absent or None
    if left_blink is None:
        # Eye Aspect Ratio (EAR) for left eye: top(386)-bottom(374) vs outer(263)-inner(362)
        ear_l = dist_3d(landmarks[386], landmarks[374]) / (dist_3d(landmarks[263], landmarks[362]) + 1e-6)
        left_blink = max(0.0, min(1.0, (0.24 - ear_l) / 0.14))

    if right_blink is None:
        # Eye Aspect Ratio (EAR) for right eye: top(159)-bottom(145) vs outer(33)-inner(133)
        ear_r = dist_3d(landmarks[159], landmarks[145]) / (dist_3d(landmarks[33], landmarks[133]) + 1e-6)
        right_blink = max(0.0, min(1.0, (0.24 - ear_r) / 0.14))

    if mouth_open is None:
        # Mouth Aspect Ratio (MAR): upper(13)-lower(14) vs left(291)-right(61)
        mar = dist_3d(landmarks[13], landmarks[14]) / (dist_3d(landmarks[291], landmarks[61]) + 1e-6)
        mouth_open = max(0.0, min(1.0, (mar - 0.08) / 0.35))

    if smile is None:
        mouth_w = dist_3d(landmarks[291], landmarks[61])
        smile = max(0.0, min(1.0, (mouth_w / eye_dist - 0.72) / 0.28))

    left_blink = round(float(left_blink), 3)
    right_blink = round(float(right_blink), 3)
    mouth_open = round(float(mouth_open), 3)
    smile = round(float(smile), 3)

    is_blinking = (left_blink > 0.45 or right_blink > 0.45)
    is_mouth_open = (mouth_open > 0.35)
    is_smiling = (smile > 0.40)

    # Serialize landmarks
    serialized_face_lm = serialize_landmarks(landmarks)

    return {
        "detected": True,
        "head_rotation": head_rotation,
        "expressions": {
            "left_eye_blink": left_blink,
            "right_eye_blink": right_blink,
            "is_blinking": is_blinking,
            "mouth_open": mouth_open,
            "is_mouth_open": is_mouth_open,
            "smile": smile,
            "is_smiling": is_smiling,
        },
        "keypoints": kp,
        "blendshapes": {k: round(v, 4) for k, v in bs_map.items()},
        "landmarks": serialized_face_lm,
    }


# ==============================================================================
# Motion Classifier (Body Actions: Standing, Squat, Jump, Left, Right, Lean)
# ==============================================================================

class MotionClassifier:
    """
    Analyzes body pose landmarks over time to recognize:
    - Neutral standing
    - Lateral movement (Step Left / Step Right)
    - Squatting
    - Jumping
    - Forward / Backward leaning
    """

    def __init__(self):
        # Baseline reference points
        self.calibrated = False
        self.baseline_center_x: float = 0.5
        self.baseline_hip_y: float = 0.6
        self.baseline_torso_height: float = 0.3
        self.baseline_lean_z: float = 0.0

        # History buffer for velocity calculation (timestamp, hip_y, center_x)
        self.history = deque(maxlen=15)

        # Thresholds (tunable)
        self.squat_knee_angle_threshold: float = 140.0   # Knees bent below 140 deg
        self.squat_hip_drop_threshold: float = 0.08      # Hip drops by 8% of frame
        self.jump_velocity_threshold: float = -0.35      # Upward speed (negative y)
        self.jump_height_threshold: float = -0.06        # Hip at least 6% higher than baseline
        self.lateral_move_threshold: float = 0.045       # Moved 4.5% left/right of center
        self.lean_threshold: float = 0.045               # Lean forward/backward offset threshold

        # Calibration buffer
        self._calibration_frames = []
        self._auto_calibrate_count = 30

        # Jump state debounce
        self._jump_cooldown_until = 0.0

    def reset_calibration(self):
        """Force recalibration of neutral standing position."""
        self.calibrated = False
        self.baseline_lean_z = 0.0
        self._calibration_frames.clear()

    def update(self, landmarks: List[Any]) -> Dict[str, Any]:
        """
        Process a list of 33 normalized landmarks from MediaPipe.
        Returns a structured dictionary of movement classification and metrics.
        """
        now = time.perf_counter()

        if not landmarks or len(landmarks) < 33:
            return {
                "detected": False,
                "state": "NO_BODY",
                "lateral": "CENTER",
                "lean": "NEUTRAL",
                "is_squatting": False,
                "is_jumping": False,
                "calibrated": self.calibrated,
                "metrics": {
                    "avg_knee_angle": 0.0,
                    "left_knee_angle": 0.0,
                    "right_knee_angle": 0.0,
                    "hip_y": 0.0,
                    "hip_drop": 0.0,
                    "body_center_x": round(self.baseline_center_x, 4),
                    "baseline_center_x": round(self.baseline_center_x, 4),
                    "lateral_offset": 0.0,
                    "lateral_velocity": 0.0,
                    "vertical_velocity": 0.0,
                    "torso_lean_z": 0.0,
                    "baseline_lean_z": round(self.baseline_lean_z, 4),
                    "lean_offset": 0.0,
                    "lean": "NEUTRAL",
                },
            }

        # Key coordinates
        left_hip = (landmarks[23].x, landmarks[23].y)
        right_hip = (landmarks[24].x, landmarks[24].y)
        left_knee = (landmarks[25].x, landmarks[25].y)
        right_knee = (landmarks[26].x, landmarks[26].y)
        left_ankle = (landmarks[27].x, landmarks[27].y)
        right_ankle = (landmarks[28].x, landmarks[28].y)
        left_shoulder = (landmarks[11].x, landmarks[11].y)
        right_shoulder = (landmarks[12].x, landmarks[12].y)

        # Computed body centers
        hip_center_x = (left_hip[0] + right_hip[0]) / 2.0
        hip_center_y = (left_hip[1] + right_hip[1]) / 2.0
        shoulder_center_x = (left_shoulder[0] + right_shoulder[0]) / 2.0
        shoulder_center_y = (left_shoulder[1] + right_shoulder[1]) / 2.0

        # Z depths for forward/backward lean detection
        left_shoulder_z = float(getattr(landmarks[11], "z", 0.0) or 0.0)
        right_shoulder_z = float(getattr(landmarks[12], "z", 0.0) or 0.0)
        left_hip_z = float(getattr(landmarks[23], "z", 0.0) or 0.0)
        right_hip_z = float(getattr(landmarks[24], "z", 0.0) or 0.0)

        shoulder_center_z = (left_shoulder_z + right_shoulder_z) / 2.0
        hip_center_z = (left_hip_z + right_hip_z) / 2.0
        torso_lean_z = shoulder_center_z - hip_center_z

        body_center_x = (hip_center_x + shoulder_center_x) / 2.0
        torso_height = abs(hip_center_y - shoulder_center_y)

        # Knee angles
        left_knee_angle = calculate_angle(left_hip, left_knee, left_ankle)
        right_knee_angle = calculate_angle(right_hip, right_knee, right_ankle)
        avg_knee_angle = (left_knee_angle + right_knee_angle) / 2.0

        # Auto-calibration on startup (collecting baseline while standing)
        if not self.calibrated:
            self._calibration_frames.append((body_center_x, hip_center_y, torso_height, torso_lean_z))
            if len(self._calibration_frames) >= self._auto_calibrate_count:
                self.baseline_center_x = sum(f[0] for f in self._calibration_frames) / len(self._calibration_frames)
                self.baseline_hip_y = sum(f[1] for f in self._calibration_frames) / len(self._calibration_frames)
                self.baseline_torso_height = sum(f[2] for f in self._calibration_frames) / len(self._calibration_frames)
                self.baseline_lean_z = sum(f[3] for f in self._calibration_frames) / len(self._calibration_frames)
                self.calibrated = True

        # Append to velocity history (now, hip_center_y, body_center_x)
        self.history.append((now, hip_center_y, body_center_x))

        # Velocities calculated from recent frames
        vertical_velocity = 0.0
        lateral_velocity = 0.0
        if len(self.history) >= 3:
            oldest = self.history[0]
            dt = now - oldest[0]
            if dt > 0.05:
                vertical_velocity = (hip_center_y - oldest[1]) / dt
                lateral_velocity = (body_center_x - oldest[2]) / dt

        # Relative displacements compared to baseline
        hip_drop = hip_center_y - self.baseline_hip_y
        lateral_offset = body_center_x - self.baseline_center_x
        lean_offset = torso_lean_z - self.baseline_lean_z

        # Detect Squat
        is_squatting = (
            avg_knee_angle < self.squat_knee_angle_threshold
            or hip_drop > self.squat_hip_drop_threshold
        )

        # Detect Jump
        is_jumping = False
        if not is_squatting and now > self._jump_cooldown_until:
            if (vertical_velocity < self.jump_velocity_threshold and hip_drop < -0.03) or (hip_drop < self.jump_height_threshold):
                is_jumping = True
                self._jump_cooldown_until = now + 0.35

        if now <= self._jump_cooldown_until:
            is_jumping = True

        # Lateral movement (Left / Right)
        lateral_state = "CENTER"
        if lateral_offset < -self.lateral_move_threshold:
            lateral_state = "LEFT"
        elif lateral_offset > self.lateral_move_threshold:
            lateral_state = "RIGHT"

        # Forward / Backward Lean movement
        lean_state = "NEUTRAL"
        if lean_offset < -self.lean_threshold:
            lean_state = "FORWARD"
        elif lean_offset > self.lean_threshold:
            lean_state = "BACKWARD"

        # Overall primary state
        if is_jumping:
            state = "JUMP"
        elif is_squatting:
            state = "SQUAT"
        elif lateral_state == "LEFT":
            state = "MOVE_LEFT"
        elif lateral_state == "RIGHT":
            state = "MOVE_RIGHT"
        elif lean_state == "FORWARD":
            state = "FORWARD"
        elif lean_state == "BACKWARD":
            state = "BACKWARD"
        else:
            state = "STANDING"

        return {
            "detected": True,
            "state": state,
            "lateral": lateral_state,
            "lean": lean_state,
            "is_squatting": is_squatting,
            "is_jumping": is_jumping,
            "calibrated": self.calibrated,
            "metrics": {
                "avg_knee_angle": round(avg_knee_angle, 1),
                "left_knee_angle": round(left_knee_angle, 1),
                "right_knee_angle": round(right_knee_angle, 1),
                "hip_y": round(hip_center_y, 4),
                "hip_drop": round(hip_drop, 4),
                "body_center_x": round(body_center_x, 4),
                "baseline_center_x": round(self.baseline_center_x, 4),
                "lateral_offset": round(lateral_offset, 4),
                "lateral_velocity": round(lateral_velocity, 3),
                "vertical_velocity": round(vertical_velocity, 3),
                "torso_lean_z": round(torso_lean_z, 4),
                "baseline_lean_z": round(self.baseline_lean_z, 4),
                "lean_offset": round(lean_offset, 4),
                "lean": lean_state,
            }
        }
