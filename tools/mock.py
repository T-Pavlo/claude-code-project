# Local stand-in for Groq and the model server. Usage: python3 tools/mock.py FOLDER_WITH_MODEL_ZIPS
import http.server,json,os,re,sys
P=os.path.join(sys.argv[1] if len(sys.argv)>1 else 'Models','');busy=[0];first=[1]
class H(http.server.BaseHTTPRequestHandler):
    protocol_version='HTTP/1.1'
    def log_message(s,*a):pass
    def out(s,code,b,h={}):
        s.send_response(code)
        for k,v in h.items():s.send_header(k,v)
        s.send_header('Content-Length',str(len(b)));s.end_headers();s.wfile.write(b)
    def err(s,c,h={}):s.out(c,json.dumps({"error":{"message":"m \"q\""}}).encode(),h)
    def do_GET(s):
        if s.path.endswith('.zip'):
            d=open(P+os.path.basename(s.path),'rb').read();m=re.match(r'bytes=(\d+)-',s.headers.get('Range',''));a=int(m[1]) if m else 0
            s.send_response(206 if m else 200);s.send_header('Content-Length',str(len(d)-a));s.end_headers()
            if first[0]:first[0]=0;s.wfile.write(d[:20000000]);s.wfile.flush();s.close_connection=True;s.connection.close();return
            s.wfile.write(d[a:]);return
        s.out(200,b'{}')
    def do_POST(s):
        b=s.rfile.read(int(s.headers['Content-Length']))
        if s.headers['Authorization']!='Bearer good':return s.err(401)
        if 'transcriptions' in s.path:
            if b'RIFF' not in b or b'name="model"' not in b or b'filename="speech.wav"' not in b:return s.err(400)
            if b'name="language"' in b and b'whisper-large-v3\r' in b:return s.err(429,{'Retry-After':'600'})
            return s.out(200,json.dumps({"text":" Що таке густина?","language":"ukrainian"}).encode())
        j=json.loads(b);u=j['messages'][1]['content'];big='120b' in j['model'];assert j['reasoning_effort']=='low' and j['stream']
        if u=='LIMIT' and big:return s.err(429,{'Retry-After':'3000'})
        if u=='EXHAUSTED':return s.err(429,{'Retry-After':'3000'})
        if u=='BUSY':
            busy[0]+=1
            if busy[0]<=2:return s.err(429,{'Retry-After':'2'})
        def ev(t,f=None):return('data: '+json.dumps({"choices":[{"delta":{"content":t} if t else {},"finish_reason":f}]})+'\n\n').encode()
        r=b''.join(ev(t) for t in['Привіт',', ','світе!'])
        if u!='CUT':r+=ev(None,'stop')+b'data: [DONE]\n\n'
        s.out(200,r,{'Content-Type':'text/event-stream'})
http.server.ThreadingHTTPServer(('127.0.0.1',8099),H).serve_forever()
