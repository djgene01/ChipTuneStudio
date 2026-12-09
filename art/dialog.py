import sys, os, json; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from ps import call, view
K,W,G,S="#080820","#F4F4FF","#F8D830","#78E0F8"
BLUES=["#4C68E8","#3450D0","#24389F","#1C2C98","#141E78","#101868"]
icon=json.load(open("icon_pixels.json"))
def icon_rows(scale):
    out=[]
    for r in icon["rows"]:
        line="".join(c*scale for c in r)
        out += [line]*scale
    return out
leg=dict(icon["legend"])

print(call("new_sprite", width=493, height=312, discard_changes=True))
call("draw", ops=[{"type":"rect","x0":0,"y0":0,"x1":492,"y1":311,"color":"#FFFFFF","filled":True},
    {"type":"rect","x0":0,"y0":0,"x1":163,"y1":311,"color":K,"filled":True},
    {"type":"rect","x0":3,"y0":3,"x1":160,"y1":308,"color":W,"filled":True},
    {"type":"rect","x0":6,"y0":6,"x1":157,"y1":305,"color":K,"filled":True},
    {"type":"rect","x0":8,"y0":8,"x1":155,"y1":303,"color":BLUES[1],"filled":True}])
print(call("gradient_fill", x0=80, y0=8, x1=80, y1=303, colors=BLUES, dither="bayer", region="contiguous"))
# sparkles
sp=[(24,20),(136,44),(30,150),(140,170),(20,236),(128,270)]
for x,y in sp:
    call("paint_rows", x=x-1, y=y-1, rows=[".s.","sws",".s."], legend={"s":S,"w":"#FFFFFF"})
print(call("paint_rows", x=18, y=26, rows=icon_rows(4), legend=leg))
print(call("draw_text", text="CHIPTUNE", x=40, y=172, color=G, font="bold", outline=K, shadow=K))
print(call("draw_text", text="STUDIO", x=51, y=190, color=W, font="bold", outline=K, shadow=K))
# square wave strip
pts=[]; x=18; hi=True
while x<146:
    y=232 if hi else 244
    pts.append((x,y)); x2=min(x+16,146); pts.append((x2,y)); x=x2; hi=not hi
ops=[]
for (a,b) in zip(pts,pts[1:]):
    for d in (0,1):
        ops.append({"type":"line","x0":a[0],"y0":a[1]+d,"x1":b[0],"y1":b[1]+d,"color":S})
        ops.append({"type":"line","x0":a[0]+d,"y0":a[1],"x1":b[0]+d,"y1":b[1],"color":S})
call("draw", ops=ops)
print(call("draw_text", text="POLYPHONIC CHIPTUNE\nFOR RETRO CONSOLES", x=18, y=262, color="#C8D4FF", font="small"))
print(call("draw_text", text="V1.11.0", x=18, y=288, color=G, font="small"))
print(call("save", path=r"Z:\ChipTuneStudio\art\installer-dialog.pxs"))
print(call("export", path=r"Z:\ChipTuneStudio\art\installer-dialog.bmp", format="bmp"))
print(view(r"Z:\ChipTuneStudio\art\view_dialog.png", scale=2))
