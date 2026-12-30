// gcc -O3 -march=native -fopenmp ; reads raw scene, renders W x H rgb
#include <stdio.h>
#include <stdlib.h>
#include <math.h>
#include <string.h>
typedef struct{float x,y,z;}V; 
static int N,HT; static unsigned char *K,*S; /*kind, shape: 0 none,8 full,1-7 layer,16+c piece*/ static float *T; /*textures 32x32x4 each*/
#define AT(x,y,z) (((long)(z)*N+(x))*HT+(y))
static V v(float a,float b,float c){V r={a,b,c};return r;} static V ad(V a,V b){return v(a.x+b.x,a.y+b.y,a.z+b.z);} static V mu(V a,float s){return v(a.x*s,a.y*s,a.z*s);} static float dt(V a,V b){return a.x*b.x+a.y*b.y+a.z*b.z;}
static V nm(V a){return mu(a,1/sqrtf(dt(a,a)));}
typedef struct{float t;int face,k,s,x,y,z;}Hit; /*face 0 x-,1 x+,2 y-,3 y+,4 z-,5 z+*/
static int box(V o,V d,float*b,float*tt,int*f,float tmin){float tn=-1e9,tx=1e9;int fn=0;float O[3]={o.x,o.y,o.z},D[3]={d.x,d.y,d.z};for(int a=0;a<3;a++){float i=1/(D[a]==0?1e-9f:D[a]);float t0=(b[a]-O[a])*i,t1=(b[a+3]-O[a])*i;int ff=2*a;if(t0>t1){float q=t0;t0=t1;t1=q;ff++;}if(t0>tn){tn=t0;fn=ff;}if(t1<tx)tx=t1;}if(tn>=tx||tn<tmin)return 0;*tt=tn;*f=fn;return 1;}
static unsigned hs(int x,int y,int z){unsigned h=x*73856093u^y*19349663u^z*83492791u;h^=h>>13;h*=0x5bd1e995;return h^h>>15;}
static int cast(V o,V d,float tmax,Hit*h,int water){int x=floorf(o.x),y=floorf(o.y),z=floorf(o.z);int sx=d.x>0?1:-1,sy=d.y>0?1:-1,sz=d.z>0?1:-1;float ix=fabsf(1/(d.x==0?1e-9f:d.x)),iy=fabsf(1/(d.y==0?1e-9f:d.y)),iz=fabsf(1/(d.z==0?1e-9f:d.z));float tx=(d.x>0?x+1-o.x:o.x-x)*ix,ty=(d.y>0?y+1-o.y:o.y-y)*iy,tz=(d.z>0?z+1-o.z:o.z-z)*iz,t=0;
 while(t<tmax){ if(y<0||(y>=HT&&sy>0))return 0; if(x>=0&&z>=0&&x<N&&z<N&&y<HT){long i=AT(x,y,z);int s=S[i];
   if(s&&!(K[i]==9&&!water)){float bs[4][6];int n=0;if(s<=8){float q[6]={x,y,z,x+1,y+s/8.f,z+1};memcpy(bs[n++],q,24);}else for(int c=0;c<4;c++)if(s>>c&1&&s>=16){float q[6]={x+(c&1)*.5f,y,z+(c>>1)*.5f,x+(c&1)*.5f+.5f,y+1,z+(c>>1)*.5f+.5f};memcpy(bs[n++],q,24);}
    float b=1e9;int bf=0,f;float tt;for(int j=0;j<n;j++)if(box(o,d,bs[j],&tt,&f,1e-4f)&&tt<b){b=tt;bf=f;}
    if(b<tmax){ if(K[i]==8){V p=ad(o,mu(d,b));if((hs((int)floorf(p.x*8+.01f),(int)floorf(p.y*8+.01f),(int)floorf(p.z*8+.01f))&7)<2)goto next;} h->t=b;h->face=bf;h->k=K[i];h->s=s;h->x=x;h->y=y;h->z=z;return 1;}}}
   else if((x<0&&sx<0)||(x>=N&&sx>0)||(z<0&&sz<0)||(z>=N&&sz>0))return 0;
  next: if(tx<ty&&tx<tz){t=tx;tx+=ix;x+=sx;}else if(ty<tz){t=ty;ty+=iy;y+=sy;}else{t=tz;tz+=iz;z+=sz;}} return 0;}
static void tex(int t,float u,float w,float*c){int a=((int)floorf(u*32)%32+32)%32,b=((int)floorf(w*32)%32+32)%32;memcpy(c,T+((t*32+b)*32+a)*4,16);}
/* kinds:1 fert low,2 fert medium,3 grassed low,4 grassed medium,5 rock,6 sand,7 gravel,8 leaves,9 water,10 log,11 built,12 sparse grass medium,13 forest */
static V col(Hit*h,V p){float u,w,c[4];int top=h->face==3;float fx=p.x-floorf(p.x),fz=p.z-floorf(p.z),fy=p.y-h->y;if(h->face>=4)u=fx;else u=fz;w=1-fy;if(h->face==2||top){u=fx;w=fz;}
 V r;int k=h->k;switch(k){case 5:tex(7,u,w,c);r=v(c[0],c[1],c[2]);break;case 6:tex(6,u,w,c);r=v(c[0],c[1],c[2]);break;case 7:tex(5,u,w,c);r=v(c[0],c[1],c[2]);break;case 8:{float q=.75f+.25f*(hs(p.x*16,p.y*16,p.z*16)&255)/255.f;return v(.20f*q,.33f*q,.11f*q);}case 9:return v(.12f,.25f,.33f);case 10:return v(.28f,.21f,.14f);case 11:return v(.45f,.42f,.38f);
 default:{tex(k==1||k==3||k==13?0:1,u,w,c);r=v(c[0],c[1],c[2]);if(k>=3){float g[4]={0,0,0,0};int o=k==12?4:2; if(top)tex(o+10,u,w,g);else if(h->face!=2){float dw=h->s/8.f-fy;tex(o,u,dw,g);} float a=g[3];V m=k==13?v(.62f,.60f,.36f):v(.62f,.76f,.46f);if(!top)m=v(m.x*.95f,m.y*.95f,m.z*.8f); r=ad(mu(r,1-a),mu(v(g[0]*m.x,g[1]*m.y,g[2]*m.z),a));}}}
 return r;}
int main(int c,char**a){/* scene out W H  ox oy oz  tx ty tz fov*/FILE*f=fopen(a[1],"rb");int hd[2];fread(hd,4,2,f);N=hd[0];HT=hd[1];long n=(long)N*N*HT;K=malloc(n);S=malloc(n);fread(K,1,n,f);fread(S,1,n,f);T=malloc(16*32*32*16);fread(T,16,16*32*32,f);fclose(f);
 int W=atoi(a[3]),H=atoi(a[4]);V o=v(atof(a[5]),atof(a[6]),atof(a[7])),q=v(atof(a[8]),atof(a[9]),atof(a[10]));float fv=tanf(atof(a[11])*.00872665f);V fw=nm(ad(q,mu(o,-1))),rt=nm(v(-fw.z,0,fw.x)),up=v(rt.y*fw.z-rt.z*fw.y,rt.z*fw.x-rt.x*fw.z,rt.x*fw.y-rt.y*fw.x);
 V sun=nm(v(atof(a[12]),atof(a[13]),atof(a[14])));unsigned char*im=malloc(W*H*3);
 #pragma omp parallel for schedule(dynamic,8)
 for(int j=0;j<H;j++)for(int i=0;i<W;i++){V s=v(0,0,0);for(int e=0;e<4;e++){float X=((i+.25f+.5f*(e&1))/W*2-1)*fv*W/H,Y=(1-(j+.25f+.5f*(e>>1))/H*2)*fv;V d=nm(ad(fw,ad(mu(rt,X),mu(up,Y))));V sky=ad(mu(v(.62f,.74f,.86f),1),mu(v(-.25f,-.2f,-.08f),fmaxf(d.y,0)));Hit h;V r=sky;if(cast(o,d,600,&h,1)){V p=ad(o,mu(d,h.t));V nn[6]={{-1,0,0},{1,0,0},{0,-1,0},{0,1,0},{0,0,-1},{0,0,1}};V nr=nn[h.face];V al=col(&h,ad(p,mu(nr,-1e-3f)));float l=fmaxf(dt(nr,sun),0);V p2=ad(p,mu(nr,2e-3f));Hit g;if(l>0&&cast(p2,sun,120,&g,0))l=0;
   float oc=0;for(int m=0;m<6;m++){unsigned z=hs(i*4+e+m*7919,j,m);float u=(z&1023)/1023.f*6.2832f,w=((z>>10)&1023)/1023.f;float rr=sqrtf(w);V t1=fabsf(nr.y)>.5f?v(1,0,0):v(0,1,0),t2=v(nr.y*t1.z-nr.z*t1.y,nr.z*t1.x-nr.x*t1.z,nr.x*t1.y-nr.y*t1.x);V dd=nm(ad(ad(mu(t1,rr*cosf(u)),mu(t2,rr*sinf(u))),mu(nr,sqrtf(1-w)+.01f)));if(!cast(p2,dd,5,&g,0))oc+=1/6.f;}
   float amb=(.30f+.12f*nr.y)*(.35f+.65f*oc);V L=ad(mu(v(1.0f,.95f,.84f),l*1.05f),mu(v(.85f,.95f,1.1f),amb*1.5f));r=v(al.x*L.x*1.35f,al.y*L.y*1.35f,al.z*L.z*1.35f);float fg=1-expf(-h.t/420);r=ad(mu(r,1-fg),mu(sky,fg));}s=ad(s,mu(r,.25f));}
  float ch[3]={s.x,s.y,s.z};for(int m=0;m<3;m++){float g=ch[m]<0?0:ch[m]>1?1:ch[m];im[(j*W+i)*3+m]=g*255;}}
 f=fopen(a[2],"wb");fprintf(f,"P6 %d %d 255\n",W,H);fwrite(im,3,W*H,f);fclose(f);}
