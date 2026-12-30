import numpy as np,gzip,struct
def load(p):
    b=gzip.open(p).read(); size,h,lo=struct.unpack('<iii',b[:12]); n=size*size*h*2
    a=np.frombuffer(b,'<u2',n,12).reshape(size,size,h,2); o=12+n*2
    c=struct.unpack('<i',b[o:o+4])[0]; o+=4; codes=[]
    for _ in range(c):
        l=0;s=0
        while True:
            v=b[o];o+=1;l|=(v&127)<<s;s+=7
            if v<128:break
        codes.append(b[o:o+l].decode());o+=l
    return lo,a,codes   # a[z,x,y,(solid,fluid)]
