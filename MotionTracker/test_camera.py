
import cv2

print("Scanning available cameras...")

available_cameras = []

for index in range(10):
    camera = cv2.VideoCapture(index, cv2.CAP_DSHOW)

    if camera.isOpened():
        success, frame = camera.read()

        if success and frame is not None:
            height, width = frame.shape[:2]
            available_cameras.append(index)
            print(f"Camera {index}: WORKING ({width}x{height})")
        else:
            print(f"Camera {index}: Opened, but no frame")

        camera.release()
    else:
        print(f"Camera {index}: Not available")

print("\nAvailable camera indexes:", available_cameras)
