"""Draws an airfield plan from above (#2607): AIRFIELD_DUMP=<dir> dotnet test --filter AirfieldPlanTests writes <dir>/<code>.txt, then
python tools/airfield-plan-draw.py <code>.txt out.png <x> <y> <metres across>   (x, y: metres east and north of the airport). Needs Pillow."""
import sys,math
from PIL import Image,ImageDraw
src,out,cx,cy,span=sys.argv[1],sys.argv[2],*map(float,sys.argv[3:6]);W=1500;S=W/span
P=lambda t:[((float(a)-cx)*S+W/2,(cy-float(b))*S+W/2) for a,b in (q.split(',') for q in t)]
im=Image.new("RGB",(W,W),(110,140,80));d=ImageDraw.Draw(im)
C=dict(White=(255,255,255),Yellow=(255,215,0),Red=(230,30,30),Green=(0,255,90),Blue=(40,80,255),WarmWhite=(255,240,200))
late=[]
for l in open(src):
    t=l.split()
    if t[0]=="area": d.polygon(P(t[2:]),fill=(95,95,98) if t[1]=="apron" else (170,110,90))
    elif t[0]=="band": d.line(P(t[3:]),fill=(80,80,84) if t[1]=="taxi" else (60,60,64),width=max(1,int(float(t[2])*S)),joint="curve")
    else: late.append(t)
for t in late:
    if t[0]=="paint": d.line(P(t[3:]),fill=C[t[1]],width=max(1,round(float(t[2])*S)))
    elif t[0]=="light":
        for x,y in P(t[3:]): r=max(1.5,.5*S); d.ellipse((x-r,y-r,x+r,y+r),fill=C[t[1]])
    elif t[0]=="sign":
        x,y=P([t[2]])[0]; d.text((x,y)," ".join(t[3:]),fill=(255,120,255)); h=math.radians(float(t[1])); d.line((x,y,x+12*math.sin(h),y-12*math.cos(h)),fill=(255,0,255),width=2)
    elif t[0]=="mark":
        x,y=P([t[2]])[0]; d.rectangle((x-4,y-4,x+4,y+4),fill=(0,255,255)); d.text((x+6,y-5),t[1],fill=(0,255,255))
im.save(out)
