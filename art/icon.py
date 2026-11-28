import sys, os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from ps import call
import json
K,W,G,g,S,s="#080820","#F4F4FF","#F8D830","#B07818","#78E0F8","#2878C8"
print(call("set_layer", layer=0, name="Window"))
# rounded window: ink outer, white border, ink inner, blue fill
ops=[{"type":"clear"},
 {"type":"rect","x0":1,"y0":0,"x1":30,"y1":31,"color":K,"filled":True},
 {"type":"rect","x0":0,"y0":1,"x1":31,"y1":30,"color":K,"filled":True},
 {"type":"rect","x0":2,"y0":1,"x1":29,"y1":30,"color":W,"filled":True},
 {"type":"rect","x0":1,"y0":2,"x1":30,"y1":29,"color":W,"filled":True},
 {"type":"rect","x0":3,"y0":3,"x1":28,"y1":28,"color":K,"filled":True},
 {"type":"rect","x0":4,"y0":4,"x1":27,"y1":27,"color":"#3450D0","filled":True}]
print(call("draw", ops=ops))
print(call("gradient_fill", x0=15, y0=4, x1=15, y1=27, colors=["#4C68E8","#3450D0","#24389F","#1C2C98","#141E78","#101868"], dither="bayer", region="contiguous"))
# note layer
print(call("add_layer", name="Note"))
note=[
"....GGGGGGGGGGg",
"....GGGGGGGGGGg",
"....Gg.......Gg",
"....Gg.......Gg",
"....Gg.......Gg",
"....Gg.......Gg",
"....Gg.......Gg",
"....Gg.......Gg",
"..GGGg.....GGGg",
".GGGGGg...GGGGGg",
"GGGGGGg..GGGGGGg",
"GGGGGg...GGGGGg.",
".gggg.....gggg..",
]
print(call("paint_rows", x=7, y=6, rows=note, legend={"G":G,"g":g}))
print(call("drop_shadow", color=K, dx=1, dy=1))
# wave layer
print(call("add_layer", name="Wave"))
pts=[(6,22),(9,22),(9,25),(13,25),(13,22),(17,22),(17,25),(21,25),(21,22),(25,22),(25,25)]
ops=[{"type":"line","x0":a[0],"y0":a[1],"x1":b[0],"y1":b[1],"color":S} for a,b in zip(pts,pts[1:])]
print(call("draw", ops=ops))
