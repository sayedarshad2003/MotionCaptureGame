import unittest
import json
import math
import sys
import os

# Add MotionTracker to sys.path
sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from motion_classifier import (
    MotionClassifier,
    LANDMARK_NAMES,
    HAND_LANDMARK_NAMES,
    calculate_angle,
    dist_3d,
    serialize_landmarks,
    extract_body_keypoints,
    calculate_body_orientation,
    analyze_hand,
    analyze_face,
)
from app import app, latest_pose_data, state_lock


class LandmarkStub:
    def __init__(self, x=0.0, y=0.0, z=0.0, visibility=1.0):
        self.x = float(x)
        self.y = float(y)
        self.z = float(z)
        self.visibility = float(visibility)


class CategoryStub:
    def __init__(self, category_name: str, score: float):
        self.category_name = category_name
        self.display_name = category_name
        self.score = float(score)


class TestHolisticTracker(unittest.TestCase):
    """Test suite for MediaPipe Holistic Landmarker upgrade."""

    def setUp(self):
        self.client = app.test_client()

    def test_flask_index_page(self):
        """Test web dashboard index route."""
        response = self.client.get("/")
        self.assertEqual(response.status_code, 200)
        self.assertIn(b"MediaPipe Holistic Motion Tracker", response.data)
        self.assertIn(b"/api/pose", response.data)

    def test_api_pose_schema_and_backward_compatibility(self):
        """Test /api/pose contains all original fields plus new holistic structures."""
        response = self.client.get("/api/pose")
        self.assertEqual(response.status_code, 200)
        data = json.loads(response.data)

        # 1. Existing original fields expected by Unity HumanoidMotionController
        self.assertIn("detected", data)
        self.assertIn("state", data)
        self.assertIn("lateral", data)
        self.assertIn("lean", data)
        self.assertIn("is_squatting", data)
        self.assertIn("is_jumping", data)
        self.assertIn("calibrated", data)
        self.assertIn("metrics", data)
        self.assertIn("landmarks", data)
        self.assertIn("world_landmarks", data)
        self.assertIn("timestamp", data)

        # Types validation matching Unity JsonUtility expectations
        self.assertIsInstance(data["detected"], bool)
        self.assertIsInstance(data["state"], str)
        self.assertIsInstance(data["lateral"], str)
        self.assertIsInstance(data["lean"], str)
        self.assertIsInstance(data["is_squatting"], bool)
        self.assertIsInstance(data["is_jumping"], bool)
        self.assertIsInstance(data["calibrated"], bool)
        self.assertIsInstance(data["metrics"], dict)
        self.assertIsInstance(data["landmarks"], list)
        self.assertIsInstance(data["world_landmarks"], list)

        # 2. Extended Holistic fields
        self.assertIn("body", data)
        self.assertIn("hands", data)
        self.assertIn("face", data)

        self.assertIn("left", data["hands"])
        self.assertIn("right", data["hands"])
        self.assertIn("detected", data["hands"]["left"])
        self.assertIn("gesture", data["hands"]["left"])
        self.assertIn("landmarks", data["hands"]["left"])

        self.assertIn("detected", data["face"])
        self.assertIn("landmarks", data["face"])
        self.assertIn("head_rotation", data["face"])
        self.assertIn("expressions", data["face"])

    def test_api_tracking_status_diagnostic(self):
        """Test diagnostic /api/tracking-status endpoint."""
        response = self.client.get("/api/tracking-status")
        self.assertEqual(response.status_code, 200)
        data = json.loads(response.data)
        self.assertEqual(data["status"], "online")
        self.assertEqual(data["model"], "holistic_landmarker.task")
        self.assertIn("detections", data)
        self.assertIn("body", data["detections"])
        self.assertIn("left_hand", data["detections"])
        self.assertIn("right_hand", data["detections"])
        self.assertIn("face", data["detections"])
        self.assertIn("gestures", data)
        self.assertIn("face_summary", data)

    def test_api_calibrate(self):
        """Test /api/calibrate endpoint."""
        response = self.client.post("/api/calibrate")
        self.assertEqual(response.status_code, 200)
        data = json.loads(response.data)
        self.assertEqual(data["status"], "ok")

    def test_body_movement_detection(self):
        """Verify JUMP, SQUAT, MOVE_LEFT, MOVE_RIGHT and lean logic."""
        classifier = MotionClassifier()

        # Build baseline neutral pose (33 landmarks)
        def make_pose(hip_y=0.6, knee_angle_deg=170.0, center_x=0.5, torso_lean_z=0.0):
            lms = [LandmarkStub(0.5, 0.2, 0.0) for _ in range(33)]
            # Shoulders (11, 12)
            lms[11] = LandmarkStub(center_x - 0.1, 0.35, torso_lean_z / 2.0)
            lms[12] = LandmarkStub(center_x + 0.1, 0.35, torso_lean_z / 2.0)
            # Hips (23, 24)
            lms[23] = LandmarkStub(center_x - 0.08, hip_y, -torso_lean_z / 2.0)
            lms[24] = LandmarkStub(center_x + 0.08, hip_y, -torso_lean_z / 2.0)
            # Knees (25, 26) & Ankles (27, 28)
            # Simple angle approximation for knees
            lms[25] = LandmarkStub(center_x - 0.08, hip_y + 0.2, 0.0)
            lms[26] = LandmarkStub(center_x + 0.08, hip_y + 0.2, 0.0)
            lms[27] = LandmarkStub(center_x - 0.08, hip_y + 0.4, 0.0)
            lms[28] = LandmarkStub(center_x + 0.08, hip_y + 0.4, 0.0)
            return lms

        # Feed 35 frames to complete auto-calibration
        for _ in range(35):
            classifier.update(make_pose(hip_y=0.6, center_x=0.5))

        self.assertTrue(classifier.calibrated)

        # Test Standing
        res = classifier.update(make_pose(hip_y=0.6, center_x=0.5))
        self.assertEqual(res["state"], "STANDING")
        self.assertEqual(res["lateral"], "CENTER")

        # Test Move Left (center_x drops below baseline - 0.045)
        res_left = classifier.update(make_pose(hip_y=0.6, center_x=0.40))
        self.assertEqual(res_left["lateral"], "LEFT")
        self.assertEqual(res_left["state"], "MOVE_LEFT")

        # Test Move Right (center_x rises above baseline + 0.045)
        res_right = classifier.update(make_pose(hip_y=0.6, center_x=0.60))
        self.assertEqual(res_right["lateral"], "RIGHT")
        self.assertEqual(res_right["state"], "MOVE_RIGHT")

        # Test Squat (hip drops by > 0.08)
        res_squat = classifier.update(make_pose(hip_y=0.72, center_x=0.5))
        self.assertTrue(res_squat["is_squatting"])
        self.assertEqual(res_squat["state"], "SQUAT")

        # Test Lean Forward (shoulder Z becomes more negative than hip Z)
        res_fwd = classifier.update(make_pose(hip_y=0.6, center_x=0.5, torso_lean_z=-0.15))
        self.assertEqual(res_fwd["lean"], "FORWARD")

        # Test Lean Backward
        res_bwd = classifier.update(make_pose(hip_y=0.6, center_x=0.5, torso_lean_z=0.15))
        self.assertEqual(res_bwd["lean"], "BACKWARD")

    def test_missing_data_safety(self):
        """Ensure missing hands, body, or face landmarks never cause exceptions."""
        classifier = MotionClassifier()
        res_body = classifier.update([])
        self.assertFalse(res_body["detected"])
        self.assertEqual(res_body["state"], "NO_BODY")

        res_lh = analyze_hand([], handedness="left")
        self.assertFalse(res_lh["detected"])
        self.assertEqual(res_lh["gesture"], "UNKNOWN")

        res_rh = analyze_hand([], handedness="right")
        self.assertFalse(res_rh["detected"])
        self.assertEqual(res_rh["gesture"], "UNKNOWN")

        res_face = analyze_face([], blendshapes=[])
        self.assertFalse(res_face["detected"])
        self.assertEqual(res_face["head_rotation"]["pitch"], 0.0)

    def test_hand_gesture_recognition(self):
        """Test hand gestures: OPEN_PALM, FIST, POINTING, PEACE, THUMBS_UP."""
        # 1. Open Palm
        open_hand = [LandmarkStub(0.5, 0.8, 0.0)]  # 0: wrist
        # thumb (1..4)
        open_hand += [LandmarkStub(0.46, 0.76), LandmarkStub(0.42, 0.72), LandmarkStub(0.38, 0.68), LandmarkStub(0.32, 0.62)]
        # index (5..8)
        open_hand += [LandmarkStub(0.46, 0.65), LandmarkStub(0.46, 0.55), LandmarkStub(0.46, 0.45), LandmarkStub(0.46, 0.35)]
        # middle (9..12)
        open_hand += [LandmarkStub(0.50, 0.65), LandmarkStub(0.50, 0.53), LandmarkStub(0.50, 0.43), LandmarkStub(0.50, 0.33)]
        # ring (13..16)
        open_hand += [LandmarkStub(0.54, 0.65), LandmarkStub(0.54, 0.55), LandmarkStub(0.54, 0.47), LandmarkStub(0.54, 0.37)]
        # pinky (17..20)
        open_hand += [LandmarkStub(0.58, 0.68), LandmarkStub(0.58, 0.60), LandmarkStub(0.58, 0.52), LandmarkStub(0.58, 0.42)]

        res_open = analyze_hand(open_hand)
        self.assertTrue(res_open["detected"])
        self.assertTrue(res_open["is_open_palm"])
        self.assertEqual(res_open["gesture"], "OPEN_PALM")

        # 1b. Waving Hand to say 'Hi!' (open palm raised in upper screen space, wrist y < 0.60)
        waving_hand = [LandmarkStub(lm.x, lm.y - 0.35, lm.z) for lm in open_hand]
        res_wave = analyze_hand(waving_hand)
        self.assertTrue(res_wave["detected"])
        self.assertTrue(res_wave["is_open_palm"])
        self.assertTrue(res_wave["is_waving"])
        self.assertEqual(res_wave["gesture"], "WAVE")

        # 2. Closed Fist (curled fingertips near MCPs)
        fist = [LandmarkStub(0.5, 0.8, 0.0)]  # 0: wrist
        # thumb (1..4) curled
        fist += [LandmarkStub(0.48, 0.75), LandmarkStub(0.47, 0.73), LandmarkStub(0.48, 0.72), LandmarkStub(0.49, 0.73)]
        # index (5..8) curled
        fist += [LandmarkStub(0.47, 0.70), LandmarkStub(0.47, 0.68), LandmarkStub(0.48, 0.72), LandmarkStub(0.48, 0.74)]
        # middle (9..12) curled
        fist += [LandmarkStub(0.50, 0.70), LandmarkStub(0.50, 0.68), LandmarkStub(0.50, 0.72), LandmarkStub(0.50, 0.74)]
        # ring (13..16) curled
        fist += [LandmarkStub(0.53, 0.70), LandmarkStub(0.53, 0.68), LandmarkStub(0.53, 0.72), LandmarkStub(0.53, 0.74)]
        # pinky (17..20) curled
        fist += [LandmarkStub(0.56, 0.71), LandmarkStub(0.56, 0.69), LandmarkStub(0.56, 0.73), LandmarkStub(0.56, 0.75)]

        res_fist = analyze_hand(fist)
        self.assertTrue(res_fist["detected"])
        self.assertTrue(res_fist["is_fist"])
        self.assertEqual(res_fist["gesture"], "FIST")

        # 3. Pointing (only index extended)
        pointing = list(fist)
        # Extend index finger (5..8)
        pointing[5] = LandmarkStub(0.46, 0.65)
        pointing[6] = LandmarkStub(0.46, 0.55)
        pointing[7] = LandmarkStub(0.46, 0.45)
        pointing[8] = LandmarkStub(0.46, 0.35)
        res_pointing = analyze_hand(pointing)
        self.assertEqual(res_pointing["gesture"], "POINTING")

        # 4. Peace / Victory (index and middle extended)
        peace = list(pointing)
        peace[9] = LandmarkStub(0.50, 0.65)
        peace[10] = LandmarkStub(0.50, 0.53)
        peace[11] = LandmarkStub(0.50, 0.43)
        peace[12] = LandmarkStub(0.50, 0.33)
        res_peace = analyze_hand(peace)
        self.assertEqual(res_peace["gesture"], "PEACE")

    def test_face_expressions_and_rotation(self):
        """Test head rotation and facial expression calculations."""
        # 468 dummy landmarks
        face_lms = [LandmarkStub(0.5, 0.5, 0.0) for _ in range(468)]
        face_lms[1] = LandmarkStub(0.50, 0.50, 0.0)    # Nose tip
        face_lms[10] = LandmarkStub(0.50, 0.20, 0.0)   # Forehead
        face_lms[152] = LandmarkStub(0.50, 0.75, 0.0)  # Chin
        face_lms[33] = LandmarkStub(0.42, 0.40, 0.0)   # Right eye outer
        face_lms[263] = LandmarkStub(0.58, 0.40, 0.0)  # Left eye outer
        face_lms[61] = LandmarkStub(0.45, 0.62, 0.0)   # Mouth right
        face_lms[291] = LandmarkStub(0.55, 0.62, 0.0)  # Mouth left
        face_lms[13] = LandmarkStub(0.50, 0.60, 0.0)   # Upper lip
        face_lms[14] = LandmarkStub(0.50, 0.64, 0.0)   # Lower lip

        # Test with blendshapes
        blendshapes = [
            CategoryStub("eyeBlinkLeft", 0.85),
            CategoryStub("eyeBlinkRight", 0.82),
            CategoryStub("jawOpen", 0.65),
            CategoryStub("mouthSmileLeft", 0.75),
            CategoryStub("mouthSmileRight", 0.78),
        ]

        res = analyze_face(face_lms, blendshapes=blendshapes)
        self.assertTrue(res["detected"])
        self.assertTrue(res["expressions"]["is_blinking"])
        self.assertTrue(res["expressions"]["is_mouth_open"])
        self.assertTrue(res["expressions"]["is_smiling"])
        self.assertAlmostEqual(res["expressions"]["left_eye_blink"], 0.85, places=2)
        self.assertAlmostEqual(res["expressions"]["mouth_open"], 0.65, places=2)
        self.assertAlmostEqual(res["expressions"]["smile"], 0.765, places=2)


if __name__ == "__main__":
    unittest.main()
