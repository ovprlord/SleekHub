"""A release page of our own on this test machine, so that trying the updater never touches the real one or its download count.
own-release.py <SleekHub.exe> <version> <folder with cert.pem and key.pem>"""
import hashlib, http.server, io, json, ssl, sys, zipfile
exe, version, keys = sys.argv[1:]
b = io.BytesIO()
with zipfile.ZipFile(b, 'w', zipfile.ZIP_DEFLATED) as z: z.write(exe, 'SleekHub.exe')
data = b.getvalue()
place = 'https://github.com/ovprlord/SleekHub/releases/'
page = json.dumps({'tag_name': 'v' + version, 'name': 'SleekHub ' + version, 'html_url': place + 'tag/v' + version, 'body': '', 'assets': [{
    'name': 'SleekHub.zip', 'size': len(data), 'digest': 'sha256:' + hashlib.sha256(data).hexdigest(), 'browser_download_url': f'{place}download/v{version}/SleekHub.zip'}]}).encode()

class H(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        body = page if self.path.endswith('/releases/latest') else data if self.path.endswith('/SleekHub.zip') else None
        self.send_response(200 if body else 404)
        self.send_header('Content-Length', str(len(body or b'')))
        self.end_headers()
        if body: self.wfile.write(body)
    def log_message(self, f, *a): print('OWN RELEASE', self.headers.get('Host'), f % a, flush=True)

s = http.server.ThreadingHTTPServer(('127.0.0.1', 443), H)
c = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
c.load_cert_chain(keys + '/cert.pem', keys + '/key.pem')
s.socket = c.wrap_socket(s.socket, server_side=True)
s.serve_forever()
