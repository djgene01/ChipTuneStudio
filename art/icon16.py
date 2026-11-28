import sys, os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from ps import call, view
inner = ["aaaaaaaaaa","aaGGGGGGga","bbGgbbbGgb","bbGgbbbGgb","bGGgbbGGgb","GGGgbGGGgb",
         "cggcccggcc","cSScccSScc","ScSSSScSSS","cccccccccc"]
inner[7]="cSSccSSccS"; inner[8]="SccSSccSSc"
rows = [".KKKKKKKKKKKKKK.","KWWWWWWWWWWWWWWK","KWKKKKKKKKKKKKWK"] + ["KWK"+r+"KWK" for r in inner] + \
       ["KWKKKKKKKKKKKKWK","KWWWWWWWWWWWWWWK",".KKKKKKKKKKKKKK."]
f = call("add_frame")
print(f)
print(call("set_active", frame=1, layer=0))
print(call("paint_rows", x=0, y=0, frame=1, layer=0, rows=rows, legend={
 "K":"#080820","W":"#F4F4FF","a":"#3450D0","b":"#1C2C98","c":"#101868","G":"#F8D830","g":"#B07818","S":"#78E0F8"}))
print(view(r"Z:\ChipTuneStudio\art\view_icon16.png", frame=1, scale=16))
