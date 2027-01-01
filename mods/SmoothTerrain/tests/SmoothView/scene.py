import sys,os,glob,numpy as np
from dump import load
from PIL import Image
TEXTURES=os.environ.get('VS_TEXTURES','')  # assets/survival/textures/block of the game
def corners(code):
    p=code.split('-');shape,fac=p[2],p[3]
    half={'north':3,'south':12,'west':5,'east':10};cor={'northwest':1,'northeast':2,'southwest':4,'southeast':8}
    if shape=='half':return half[fac]
    return cor[fac] if shape=='outer' else 15^cor[{'northwest':'southeast','southeast':'northwest','northeast':'southwest','southwest':'northeast'}[fac]]
def kind(c):
    c,m=c.split('|');p=c.split('-');f=p[0]
    if f=='soil':
        g=p[2];return ((1 if p[1]in('low','verylow') else 2) if g=='none' else 12 if g!='normal' else (3 if p[1]in('low','verylow') else 4)),8
    if f=='soillayer':
        k,_=kind(f'soil-{p[2]}-{p[3]}|');return k,int(p[1])
    if f=='forestfloor':return 13,8
    if f=='forestfloorlayer':return 13,int(p[1])
    if f in('sand','gravel','muddygravel'):
        n=p[-1];return (6 if f=='sand' else 7),(int(n) if n.isdigit() else 8)
    if f=='rockpiece':return 5,16+corners(c)
    if f.startswith('leaves'):return 8,8
    if f=='log':return 10,8
    if m in('Stone','Ore') and not f.startswith('loose') and 'stalag' not in f:return 5,8
    if f in('cobblestone','stonebricks','planks','cob'):return 11,8
    return 0,0
def scene(dump,out):
    lo,a,codes=load(dump);ks=[kind(c) for c in codes]
    K=np.array([k for k,_ in ks],'u1')[a[...,0]];S=np.array([s for _,s in ks],'u1')[a[...,0]]
    fl=np.array([0 if c.startswith('air') else int('ice' not in c) for c in codes],'u1')[a[...,1]].astype(bool)
    w=fl&(S==0);K[w]=9;S[w]=7
    fs=[os.path.join(TEXTURES,f+'.png') for f in ('soil/fertlow','soil/fertmedium','plant/grasscoverage/normal','plant/grasscoverage/verysparse','plant/grasscoverage/sparse','stone/gravel/granite','stone/sand/granite','stone/rock/granite1')]
    T=np.zeros((16,32,32,4),'f4')
    for i,f in enumerate(fs):
        im=np.array(Image.open(f).convert('RGBA'))/255.
        T[i]=im[:32,:32]
        if im.shape[1]==64:T[i+10]=im[:32,32:]
    with open(out,'wb') as f:np.array([a.shape[0],a.shape[2]],'<i4').tofile(f);K.tofile(f);S.tofile(f);T.tofile(f)
    return lo,K,S
if __name__=='__main__':scene(*sys.argv[1:3])
