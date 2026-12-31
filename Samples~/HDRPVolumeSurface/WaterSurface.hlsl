// Small capillary slopes and entrained bubbles, in metres. Filter the
// shortest waves with screen footprint so highlights don't crawl at distance.
float WaterHash(float2 p)
{
    float3 q = frac(p.xyx * float3(.1031,.1030,.0973));
    q += dot(q,q.yzx+33.33);
    return frac((q.x+q.y)*q.z);
}

float WaterNoise(float2 p)
{
    float2 cell=floor(p), f=frac(p);
    f=f*f*(3-2*f);
    return lerp(lerp(WaterHash(cell),WaterHash(cell+float2(1,0)),f.x),
                lerp(WaterHash(cell+float2(0,1)),WaterHash(cell+1),f.x),f.y);
}

float3 WaterSlope(float3 p, float air, float time, float footprint, out float flecks)
{
    float2 uv=p.xz+float2(.42,.81)*p.y;
    float2 drift=float2(.33,-.25)*time;
    float a=WaterNoise(uv*5+drift);
    float b=WaterNoise((uv.yx+float2(-.73,.41)*p.y)*9-drift*1.7);
    float fine=1-smoothstep(.009,.035,footprint);
    float c=WaterNoise(uv*38+float2(a,b)*2+drift*3);
    flecks=smoothstep(.45,.84,.52*c+.28*a+.20*b);
    float wave=sin(uv.x*53+uv.y*26+time*2.8+a*5+b*3);
    return (float3(a,b,lerp(.5,c,fine))-.5)*(.145+.23*air)
        +fine*float3(wave,-wave,c-.5)*(.022+.034*air);
}

// Broad ceiling reflections break into narrow streaks on disturbed normals.
float3 WaterLights(float3 reflected, float scatter)
{
    float sky=smoothstep(-.15,.56,reflected.y);
    float panel=exp(-abs(reflected.x+.32*reflected.z-.16)*27);
    float ridge=exp(-abs(reflected.z-.24*reflected.x+.55)*56);
    return (panel*.37+ridge*.57)*sky*(1-.52*scatter)*float3(.73,.91,1);
}

// A dark film breaks into small convex beads as water retreats. Their
// locations stay fixed to the receiving surface while their radii shrink.
float4 WetSurface(float2 surfaceXZ, float wet, float2 uv, float3 view)
{
    float grain=WaterNoise(surfaceXZ*8);
    float film=smoothstep(.03,.65,wet*(.65+.65*grain));
    float2 grid=mul(float2x2(.84,.54,-.54,.84),surfaceXZ)*9;
    float2 cell=floor(grid);
    float seed=WaterHash(cell);
    float2 d=frac(grid)-.19-.62*float2(seed,WaterHash(cell+7));
    float r=(.05+.135*WaterHash(cell+31))*sqrt(saturate(wet));
    float aa=max(.015,length(fwidth(grid))*.42);
    float bead=(1-smoothstep(r-aa,r+aa,length(d)))*smoothstep(.08,.48,wet)
        *smoothstep(.44,.83,WaterHash(cell+79))*(1-smoothstep(.28,.7,aa));
    float3 n=normalize(float3(d.x,r,d.y)+float3(0,.001,0));
    float spec=pow(saturate(dot(n,normalize(view+float3(.38,.84,.39)))),54);
    float3 scene=SampleCameraColor(clamp(uv-n.xz*.002*bead,.001,.999));
    float glint=pow(1-saturate(view.y),4);
    float3 color=scene*float3(.57,.65,.69)+float3(.07,.105,.13)*glint;
    color+=bead*(spec*1.6+.09*saturate(n.z+.2))*float3(.68,.89,1);
    return float4(color,saturate(.70*film+.8*bead));
}
