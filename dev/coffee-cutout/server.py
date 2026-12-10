"""Private CPU segmentation worker. Input is image bytes, never a URL or storage credentials."""
import hmac
import io
import os
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

from PIL import Image, UnidentifiedImageError

MAX_BYTES = 8 * 1024 * 1024
MAX_PIXELS = 1200 * 1200
Image.MAX_IMAGE_PIXELS = MAX_PIXELS


def create_handler(segment, token):
    if len(token) < 32:
        raise ValueError("A private segmentation token of at least 32 characters is required")
    lock = threading.BoundedSemaphore(1)

    class Handler(BaseHTTPRequestHandler):
        def log_message(self, *_):
            pass  # Never log authorization headers or image contents.

        def reply(self, status, data=b"", content_type="text/plain", headers=None):
            self.send_response(status)
            self.send_header("Content-Type", content_type)
            self.send_header("Content-Length", str(len(data)))
            for name, value in (headers or {}).items():
                self.send_header(name, value)
            self.end_headers()
            self.wfile.write(data)

        def do_GET(self):
            self.reply(200 if self.path == "/health" else 404)

        def do_POST(self):
            if self.path != "/mask":
                return self.reply(404)
            authorization = self.headers.get("Authorization", "")
            if not hmac.compare_digest(authorization.encode(), ("Bearer " + token).encode()):
                return self.reply(401)
            try:
                length = int(self.headers.get("Content-Length", "0"))
            except ValueError:
                return self.reply(400)
            if not 0 < length <= MAX_BYTES or self.headers.get("Transfer-Encoding"):
                return self.reply(413)
            if not lock.acquire(blocking=False):
                return self.reply(503, b"busy", headers={"Retry-After": "2"})
            try:
                self.connection.settimeout(30)
                data = self.rfile.read(length)
                if len(data) != length:
                    return self.reply(400)
                with Image.open(io.BytesIO(data)) as image:
                    if max(image.size) > 1200 or image.width * image.height > MAX_PIXELS or getattr(image, "n_frames", 1) != 1:
                        return self.reply(422)
                    image.load()
                result = segment(data)
                if not result or len(result) > 4 * 1024 * 1024:
                    return self.reply(422)
                self.reply(200, result, "image/png")
            except (UnidentifiedImageError, ValueError, Image.DecompressionBombError):
                self.reply(422)
            except Exception:
                self.reply(503)
            finally:
                lock.release()

    return Handler


def main():
    from rembg import new_session, remove
    token = os.environ.get("COFFEE_CUTOUT_TOKEN", "")
    if len(token) < 32:
        raise ValueError("COFFEE_CUTOUT_TOKEN is required")
    session = new_session("u2netp", providers=["CPUExecutionProvider"])
    handler = create_handler(lambda data: remove(data, session=session, only_mask=True), token)
    ThreadingHTTPServer(("0.0.0.0", 8080), handler).serve_forever()


if __name__ == "__main__":
    main()
