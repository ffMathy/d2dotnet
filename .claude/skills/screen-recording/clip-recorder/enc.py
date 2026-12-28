# enc.py name fps_webm fps_webp width bitrate framelist(each line: path seconds)
import sys,json,http.server,threading,subprocess,os,time,tempfile
from PIL import Image
EDGE=r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
def run(name,frames,w,h,dur,bitrate):
  # frames: [(path relative to cwd, ms)]
  done=threading.Event();job=json.dumps(dict(frames=frames,w=w,h=h,bitrate=bitrate,duration=dur)).encode()
  class H(http.server.SimpleHTTPRequestHandler):
    def log_message(s,*a):pass
    def do_GET(s):
      if s.path=='/job.json':s.send_response(200);s.end_headers();s.wfile.write(job)
      else:super().do_GET()
    def do_POST(s):
      b=s.rfile.read(int(s.headers['Content-Length']));s.send_response(200);s.end_headers()
      if s.path=='/out':open(f'out/{name}.webm','wb').write(b);done.set()
      else:
        print(b.decode());
        if b.startswith(b'ERR'):done.set()
  sv=http.server.ThreadingHTTPServer(('127.0.0.1',0),H);threading.Thread(target=sv.serve_forever,daemon=True).start()
  p=subprocess.Popen([EDGE,'--headless=new','--disable-gpu','--no-first-run','--user-data-dir='+os.path.abspath('edgeprof2'),f'http://127.0.0.1:{sv.server_port}/enc.html'],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
  ok=done.wait(400);p.terminate();sv.shutdown();print(name,'webm',ok,os.path.getsize(f'out/{name}.webm')//1024,'KB')
