"""Generate the project mark as an ICO with antialiased 32-bit DIBs. Python 3.9+."""
from math import hypot
from pathlib import Path
from struct import pack

def draw(size):
    # The five strokes also appear on the top bar of the WPF window.
    def sample(x, y):
        inside = hypot(max(0, abs(x - 17) - 6), max(0, abs(y - 17) - 6)) <= 11
        if not inside:
            return None
        for i,(top,bottom) in enumerate(((16,21),(11,25),(8,19),(14,26),(13,18))):
            if (x-(7+5*i))**2+max(0,top-y,y-bottom)**2 <= 1.45**2:
                return (255,255,255)
        return (29,25,25)
    pixels=bytearray()
    for y in reversed(range(size)):
        for x in range(size):
            dots=[sample((x+(i+.5)/4)*34/size,(y+(j+.5)/4)*34/size) for i in range(4) for j in range(4)]
            valid=[c for c in dots if c]
            rgb=[round(sum(c)/len(c)) for c in zip(*valid)] if valid else [0]*3
            pixels.extend(rgb+[round(255*len(valid)/16)])
    mask=bytes(((size+31)//32)*4*size)
    return pack('<IiiHHIIiiII',40,size,size*2,1,32,0,len(pixels),0,0,0,0)+pixels+mask

def main():
    sizes=(16,20,24,32,40,48,64,96,128,256)
    header=pack('<HHH',0,1,len(sizes))
    offset=len(header)+16*len(sizes)
    payload=bytearray()
    for n in sizes:
        blob=draw(n)
        header+=pack('<BBBBHHII',n%256,n%256,0,0,1,32,len(blob),offset+len(payload))
        payload.extend(blob)
    (Path(__file__).parent/'源码'/'说呗.ico').write_bytes(header+payload)

if __name__=='__main__':
    main()
