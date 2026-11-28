import sys, os, json; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from ps import call, view
K,W,G,S="#080820","#F4F4FF","#F8D830","#78E0F8"
BLUES=["#4C68E8","#3450D0","#24389F","#1C2C98","#141E78","#101868"]
icon=json.load(open("icon_pixels.json"))
print(call("new_sprite", width=493, height=58, discard_changes=False))
call("draw", ops=[{"type":"rect","x0":0,"y0":0,"x1":492,"y1":57,"color":"#FFFFFF","filled":True},
    {"type":"rect","x0":404,"y0":0,"x1":492,"y1":57,"color":K,"filled":True},
    {"type":"rect","x0":406,"y0":0,"x1":492,"y1":57,"color":W,"filled":True},
    {"type":"rect","x0":408,"y0":0,"x1":492,"y1":57,"color":K,"filled":True},
    {"type":"rect","x0":409,"y0":0,"x1":492,"y1":57,"color":BLUES[1],"filled":True}])
call("gradient_fill", x0=450, y0=0, x1=450, y1=57, colors=BLUES, dither="bayer", region="contiguous")
# square wave behind the icon
pts=[]; x=412; hi=True
while x<492:
    y=40 if hi else 47
    pts.append((x,y)); x2=min(x+10,492); pts.append((x2,y)); x=x2; hi=not hi
call("draw", ops=[{"type":"line","x0":a[0],"y0":a[1],"x1":b[0],"y1":b[1],"color":"#3898D8"} for a,b in zip(pts,pts[1:])])
print(call("paint_rows", x=435, y=13, rows=icon["rows"], legend=icon["legend"]))
for x,y in [(420,10),(480,8),(474,50)]:
    call("paint_rows", x=x-1, y=y-1, rows=[".s.","sws",".s."], legend={"s":S,"w":"#FFFFFF"})
print(call("save", path=r"Z:\ChipTuneStudio\art\installer-banner.pxs"))
print(call("export", path=r"Z:\ChipTuneStudio\art\installer-banner.bmp", format="bmp"))
print(view(r"Z:\ChipTuneStudio\art\view_banner.png", scale=2))
