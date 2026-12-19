import socket
import time

import cv2


class EyePreview:
    """Serve the annotated eye-camera image to an active local Unity recording overlay."""

    def __init__(self):
        self.socket = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self.peer = None
        self.request_until = 0.0
        self.next_frame = 0.0
        try:
            self.socket.bind(("127.0.0.1", 9757))
            self.socket.setblocking(False)
        except OSError as exc:
            print(f"眼部预览端口不可用，眼动数据仍可用: {exc}")
            self.close()

    def frame_due(self):
        if self.socket is None:
            return
        now = time.monotonic()
        for _ in range(8):
            try:
                request, peer = self.socket.recvfrom(64)
            except BlockingIOError:
                break
            except OSError:
                return
            if request == b"eye-preview":
                self.peer = peer
                self.request_until = now + 1.5

        if self.peer is None or now >= self.request_until or now < self.next_frame:
            return
        self.next_frame = now + 1.0 / 12.0
        return True

    def publish(self, frame):
        height, width = frame.shape[:2]
        scale = min(256 / width, 160 / height, 1.0)
        preview = cv2.resize(frame, (max(1, int(width * scale)), max(1, int(height * scale))),
                             interpolation=cv2.INTER_AREA)
        ok, jpeg = cv2.imencode(".jpg", preview, [cv2.IMWRITE_JPEG_QUALITY, 76])
        if ok and jpeg.nbytes <= 24000:
            try:
                self.socket.sendto(jpeg.tobytes(), self.peer)
            except OSError:
                pass

    def close(self):
        if self.socket is not None:
            self.socket.close()
            self.socket = None
