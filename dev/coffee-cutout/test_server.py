import io
import threading
import unittest
from http.server import ThreadingHTTPServer
from urllib.error import HTTPError
from urllib.request import Request, urlopen

from PIL import Image
from server import create_handler


class WorkerProtocolTests(unittest.TestCase):
    def setUp(self):
        self.calls = 0
        def segment(data):
            self.calls += 1
            return data
        self.token = "local-worker-protocol-tests-only-0000"
        self.server = ThreadingHTTPServer(("127.0.0.1", 0), create_handler(segment, self.token))
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.thread.start()
        self.url = "http://127.0.0.1:" + str(self.server.server_address[1]) + "/mask"

    def tearDown(self):
        self.server.shutdown()
        self.server.server_close()
        self.thread.join(timeout=2)

    def request(self, data, token=None):
        return urlopen(Request(self.url, data=data, headers={"Authorization": "Bearer " + (token or self.token)}), timeout=5)

    def test_auth_is_checked_before_decode(self):
        with self.assertRaises(HTTPError) as error:
            self.request(b"invalid", "wrong-token")
        self.assertEqual(401, error.exception.code)
        error.exception.close()
        self.assertEqual(0, self.calls)

    def test_invalid_image_is_rejected_without_inference(self):
        with self.assertRaises(HTTPError) as error:
            self.request(b"<svg onload='bad' />")
        self.assertEqual(422, error.exception.code)
        error.exception.close()
        self.assertEqual(0, self.calls)

    def test_bytes_are_segmented_without_accepting_urls(self):
        with io.BytesIO() as data:
            Image.new("RGB", (40, 60), "white").save(data, "PNG")
            png = data.getvalue()
        with self.request(png) as response:
            self.assertEqual("image/png", response.headers.get_content_type())
            self.assertEqual(png, response.read())
        self.assertEqual(1, self.calls)


if __name__ == "__main__":
    unittest.main()
