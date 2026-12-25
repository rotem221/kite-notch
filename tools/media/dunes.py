# The wallpaper of the page and the film: soft dunes in Kitte's colours, at two times of day.
import numpy as np, sys
from PIL import Image
W,H=2688,1680
def hexc(h): return np.array([int(h[i:i+2],16)/255 for i in (1,3,5)])
def smooth(x): return x*x*(3-2*x)
def scene(sky, glow, layers, light, out, seed=7):
    y,x=np.mgrid[0:H,0:W].astype(np.float32); u=x/W; v=y/H
    stops=[hexc(c) for c in sky]; n=len(stops)-1
    t=np.clip(v*1.25,0,1)*n; i=np.minimum(t.astype(int),n-1); f=smooth(t-i)[...,None]
    s=np.array(stops); img=s[i]*(1-f)+s[i+1]*f
    gx,gy,gr,gc,ga=glow; d=np.sqrt(((u-gx)*W/H)**2+(v-gy)**2); a=(np.exp(-(d/gr)**2)*ga)[...,None]; img=img*(1-a)+hexc(gc)*a
    for base,amp,ph,fr,top,bot,rim in layers:
        X=u*2*np.pi*fr
        ridge=base+amp*(np.sin(X+ph)+0.42*np.sin(1.9*X+ph*2.3)+0.13*np.sin(3.7*X+ph*0.7))/1.5
        dep=(v-ridge)
        k=np.clip(dep*H/1.6,0,1)[...,None]
        # slope to the light: the side that faces it is brighter
        slope=np.gradient(ridge[0])*W; lit=np.clip(0.5+slope*light*0.55,0,1)[None,:]
        fall=smooth(np.clip(dep/0.42,0,1))
        # a second fold inside the dune gives the sand its silk
        fold=np.sin(X*1.4+ph+dep*9.0)*0.5+0.5
        col=hexc(top)*(1-fall[...,None])+hexc(bot)*fall[...,None]
        b=(lit*(1-fall)*0.55+fold*0.16*(1-fall*0.6))[...,None]*rim
        col=col*(1-b)+hexc(rimc)*b
        img=img*(1-k)+col*k
    rng=np.random.default_rng(seed); img=img+(rng.random((H,W,1))-0.5)*(2.2/255)
    Image.fromarray((np.clip(img,0,1)*255+0.5).astype(np.uint8)).save(out,quality=93)
o=sys.argv[1]
rimc="#EAF4FF"
scene(["#7FA6FF","#A9C9FF","#D9E9FF","#F3E9F7"],(0.72,0.42,0.42,"#FFF6F2",0.85),[
 (0.52,0.075,0.6,0.75,"#B4CBFF","#A3BEFF",0.9),(0.60,0.085,2.6,0.68,"#8FB0FF","#7C9EFF",0.9),
 (0.70,0.080,4.4,0.80,"#6E93FF","#5578F0",0.85),(0.82,0.085,0.9,0.62,"#4C6FE4","#2F4DB8",0.75),(0.97,0.06,3.4,0.7,"#2C479F","#1B2E6B",0.6)],-1,o+"/day.jpg")
rimc="#8FB0FF"
scene(["#0A1226","#101C35","#1C2F63","#3B57A8"],(0.70,0.52,0.40,"#6589FF",0.55),[
 (0.56,0.075,0.6,0.75,"#26408A","#1E3576",0.6),(0.65,0.085,2.6,0.68,"#1C3270","#16285B",0.55),
 (0.75,0.080,4.4,0.80,"#152650","#101D40",0.5),(0.88,0.085,0.9,0.62,"#0F1B38","#0A1328",0.45)],-1,o+"/night.jpg")
