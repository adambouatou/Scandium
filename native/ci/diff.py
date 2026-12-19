import sys
a=open(sys.argv[1],'rb').read(); b=open(sys.argv[2],'rb').read(); w=int(sys.argv[3])
print(sys.argv[1], len(a), len(b))
n=min(len(a),len(b)); diff=0; mx=0; rows=set(); first=None
for i in range(0,n,4):
    if a[i:i+3]!=b[i:i+3]:
        diff+=1
        d=max(abs(a[i+k]-b[i+k]) for k in range(3))
        if d>mx: mx=d
        y=(i//4)//w; rows.add(y)
        if first is None: first=(y,(i//4)%w)
print("pixels differents",diff,"sur",n//4,"ecart max",mx,"lignes",(min(rows),max(rows),len(rows)) if rows else None,"premier",first)

frac=diff/max(1,n//4)
sys.exit(0 if (frac<=0.0005 and mx<=16) else 1)
