Shader "WaterCore/VolumeSurface" {
 Properties {
  [Header(Surface)]
  _FoamColor ("Foam Color", Color) = (.59,.77,.82,1)
  [Header(Highlights)]
  _KeyLightColor ("Key Highlight Color", Color) = (.50,.79,1,1)
  _FillLightColor ("Fill Highlight Color", Color) = (1,.72,.46,1)
  _KeyLightDirection ("Key Light Direction", Vector) = (-.35,.8,-.45,0)
  _FillLightDirection ("Fill Light Direction", Vector) = (.5,.65,.55,0)
  _HighlightIntensity ("Highlight Intensity", Range(0,8)) = 3
  [Header(Ripples)]
  _RippleStrength ("Ripple Normal Strength", Range(0,1)) = .24
 }
 SubShader {
  Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
  Pass {
   Tags { "LightMode"="ForwardOnly" }
   ZWrite Off
   ZTest Always
   Cull Off
   Blend SrcAlpha OneMinusSrcAlpha
   HLSLPROGRAM
   #pragma target 4.5
   #pragma vertex vert
   #pragma fragment frag
   #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
   #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
   #include "WaterSurface.hlsl"
   float4 _FoamColor,_KeyLightColor,_FillLightColor,_KeyLightDirection,_FillLightDirection;
   float _HighlightIntensity,_RippleStrength,_FloorY,_FilmZMin;
   float4 _BoundsMin,_BoundsMax;
   StructuredBuffer<float4> _WaterField;
   StructuredBuffer<float4> _WallFilm;
   float4 _Viewport,_FilmGrid;
   float4 wallSample(float2 uv,uint side){
    if(any(uv<0)||any(uv>=_FilmGrid.xy-1))return 0;
    int2 q=int2(uv);
    float2 f=frac(uv);
    uint i=(side*(uint)_FilmGrid.y+q.y)*(uint)_FilmGrid.x+q.x;
    uint stride=(uint)_FilmGrid.x;
    return lerp(lerp(_WallFilm[i],_WallFilm[i+1],f.x),
                lerp(_WallFilm[i+stride],_WallFilm[i+stride+1],f.x),f.y);
   }
   TEXTURE3D(_LiquidVolume);
   SAMPLER(sampler_LiquidVolume);
   float4 _VolumeOrigin,_VolumeGrid;
      StructuredBuffer<uint4> _FloorSpill;

   float4 floorSample(float2 world){
    float2 cell=(world-_VolumeOrigin.xz)*_VolumeOrigin.w-.5;
    int2 base=int2(floor(cell));
    if(any(base<0)||any(base+1>=int2(_VolumeGrid.xz)))return 0;
    uint i=base.y*(uint)_VolumeGrid.x+base.x;
    uint stride=(uint)_VolumeGrid.x;
    float2 f=frac(cell);
    return lerp(lerp(_FloorSpill[i],_FloorSpill[i+1],f.x),
                lerp(_FloorSpill[i+stride],_FloorSpill[i+stride+1],f.x),f.y)/1024;
   }

   float2 volumeSample(float3 world){
    float3 coord=(world-_VolumeOrigin.xyz)*_VolumeOrigin.w/_VolumeGrid.xyz;
    if(any(coord<0)||any(coord>1))return 0;
    return SAMPLE_TEXTURE3D_LOD(_LiquidVolume,sampler_LiquidVolume,coord,0).rg;
   }

   float4 shadeVolume(float3 origin,float3 ray,float scene,float front,float2 uv){
    float3 boxEnd=_VolumeOrigin.xyz+_VolumeGrid.xyz/_VolumeOrigin.w;
    float3 inverse=lerp(-1,1,step(0,ray))/max(abs(ray),.0001);
    float3 a=(_VolumeOrigin.xyz-origin)*inverse,b=(boxEnd-origin)*inverse;
    float3 lo=min(a,b),hi=max(a,b);
    float enter=max(.03,max(lo.x,max(lo.y,lo.z)));
    float exit=min(scene-.002,min(hi.x,min(hi.y,hi.z)));
    // The existing splat depth is only a conservative traversal hint.
    float t=max(enter,front-.43);
    const float threshold=0.25;
    float dt=.072/length(ray);
    float last=0, thickness=0, air=0;
    float2 sampleData=0;
    bool hit=false;
    [loop] for(int k=0;k<92 && t<exit;k++,t+=dt){
     sampleData=volumeSample(origin+ray*t);
     if(sampleData.x>=threshold){
      t-=dt*(sampleData.x-threshold)/max(.001,sampleData.x-last);
      t=max(t,enter);
      hit=true;
      break;
     }
     last=sampleData.x;
    }
    if(!hit)return 0;

    float3 at=origin+ray*t;
    const float e=.065;
    float3 grad=float3(
      volumeSample(at+float3(e,0,0)).x-volumeSample(at-float3(e,0,0)).x,
      volumeSample(at+float3(0,e,0)).x-volumeSample(at-float3(0,e,0)).x,
      volumeSample(at+float3(0,0,e)).x-volumeSample(at-float3(0,0,e)).x);
    float3 view=normalize(-ray);
    float3 normal=normalize(-grad+view*.0001);
    if(dot(normal,view)<0)normal=-normal;
    // Recall arrivals add a brief, shallow ripple to upward-facing water.
    if(normal.y>.05){
     float2 rippleGradient=float2(
        floorSample(at.xz+float2(.07,0)).y-floorSample(at.xz-float2(.07,0)).y,
        floorSample(at.xz+float2(0,.07)).y-floorSample(at.xz-float2(0,.07)).y);
     rippleGradient=clamp(rippleGradient,-.65,.65);
     normal=normalize(normal-float3(rippleGradient.x,0,rippleGradient.y)*(_RippleStrength*normal.y));
    }
    float flecks;
    float agitation=saturate(sampleData.y/max(.01,sampleData.x));
    normal=normalize(normal+WaterSlope(at,agitation,_Time.y,t/_ScreenSize.y,flecks));
    float3 reflected=reflect(-view,normal);
    float fresnel=.0204+.9796*pow(1-saturate(dot(normal,view)),5);
    [loop] for(int j=0;j<9;j++){
     float start=t+dt*j;
     float segment=min(dt,exit-start);
     if(segment<=0)break;
     float2 column=volumeSample(origin+ray*(start+.5*segment));
     if(j>1 && column.x<.40)break;
     float fill=smoothstep(.40,2.6,column.x);
     float path=segment*length(ray)*fill;
     thickness+=path;
     air+=path*saturate(column.y/max(.01,column.x));
    }

    float collisionAir=(1-smoothstep(.25,1.10,min(at.x-_BoundsMin.x,_BoundsMax.x-at.x)))*smoothstep(.10,.38,at.y-_FloorY)
                       *saturate(3*sampleData.y/max(.01,sampleData.x));
    float scatter=1-exp(-air*3.1-collisionAir*.8);
    float3 viewNormal=mul((float3x3)UNITY_MATRIX_V,normal);
    float2 refractUV=clamp(uv-viewNormal.xy*min(.022,.063*thickness)*(1-scatter*.9),
                          _ScreenSize.zw*.5,1-_ScreenSize.zw*.5);
    if(LinearEyeDepth(SampleCameraDepth(refractUV),_ZBufferParams)<t)refractUV=uv;
    float3 absorption=exp(-float3(3.95,2.05,1.4)*thickness);
    float3 litScene=SampleCameraColor(refractUV,scatter*2.9);
    float3 body=litScene*absorption+float3(.009,.047,.062)*(1-absorption);
    float sky=saturate(reflected.y*.5+.5);
    float3 env=lerp(float3(.027,.038,.042),float3(.32,.41,.44),sky);
    float3 bubbles=lerp(float3(.025,.078,.098),float3(.09,.17,.21),sky);
    float lip=smoothstep(.10,.40,at.y-_FloorY)*smoothstep(.13,.54,sampleData.y/max(.01,sampleData.x))
              *(1-smoothstep(.18,.45,thickness));
    float3 color=lerp(body,bubbles,scatter);
    color=lerp(color,float3(.09,.28,.36),collisionAir*.45);
    // Reflect the configured key and fill highlights from the liquid normal.
    float3 keyDir=normalize(_KeyLightDirection.xyz);
    float3 fillDir=normalize(_FillLightDirection.xyz);
    float exponent=lerp(470,85,scatter);
    float3 highlights=(pow(saturate(dot(normal,normalize(view+keyDir))),exponent)*_KeyLightColor.rgb
                      +pow(saturate(dot(normal,normalize(view+fillDir))),exponent)*_FillLightColor.rgb)
                      *_HighlightIntensity;
    color=lerp(color,env,fresnel*(1-scatter*.44));
    color+=highlights*(1-scatter*.67)+WaterLights(reflected,scatter);
    color+=float3(.032,.066,.073)*sky*smoothstep(.065,.25,thickness);
    float foamMask=agitation*(.15+flecks*1.31)*(.65+.35*lip);
    color=lerp(color,_FoamColor.rgb,saturate(foamMask)*.74);
    float wallSpray=(1-smoothstep(.4,1.0,min(at.x-_BoundsMin.x,_BoundsMax.x-at.x)))*smoothstep(.12,.36,at.y-_FloorY);
    float sprayDensity=smoothstep(.30,1.35,sampleData.x);
    float alpha=smoothstep(.006,.085,thickness)*lerp(1,lerp(.28,1,sprayDensity),wallSpray);
    return float4(color,alpha);
   }
   float4 vert(float3 pos:POSITION):SV_POSITION{return float4(pos.xy*2,0,1);}
   float3 field(int2 q){
    q=clamp(q,0,int2(_Viewport.xy)-1);
    return _WaterField[q.y*(int)_Viewport.x+q.x].xyz;
   }
   float3 surface(float2 coord){
    int2 q=int2(floor(coord));
    float2 f=frac(coord);
    float3 a=field(q),b=field(q+int2(1,0)),c=field(q+int2(0,1)),d=field(q+1);
    float4 w=float4((1-f.x)*(1-f.y),f.x*(1-f.y),(1-f.x)*f.y,f.x*f.y);
    float4 depths=float4(a.x,b.x,c.x,d.x);
    float4 weights=w*step(.01,depths);
    return float3(dot(depths,weights)/max(.0001,dot(weights,1)),
                  dot(float4(a.y,b.y,c.y,d.y),w),dot(float4(a.z,b.z,c.z,d.z),w));
   }
   float slope(float2 q,float2 axis,float z){
    float l=surface(q-axis).x-z,r=surface(q+axis).x-z;
    if(abs(l)>.16)l=0;
    if(abs(r)>.16)r=0;
    return (r-l)*.25;
   }
   float4 frag(float4 pixel:SV_POSITION):SV_Target {
    float2 uv=pixel.xy*_ScreenSize.zw;
    // HDRP renders into a texture. Account for its projection convention.
    float2 screenUV=float2(uv.x,1-uv.y);
    float2 q=screenUV*_Viewport.xy-.5;
    float3 data=surface(q);
    float z=data.x;
    float scene=LinearEyeDepth(LoadCameraDepth(uint2(pixel.xy)),_ZBufferParams);
    float2 ray=(screenUV-.5)*_Viewport.xy*float2(1,-1)/_Viewport.z;
    float3 eye=float3(ray,-1);
    float3 worldRay=mul((float3x3)UNITY_MATRIX_I_V,eye);

    float3 origin=_WorldSpaceCameraPos;
    float side=worldRay.x<0?-1:1;
    float invX=side/max(.0001,abs(worldRay.x));
    float wallX=side>0?_BoundsMax.x:_BoundsMin.x;
    float wallDepth=(wallX-origin.x)*invX;
    float filmDepth=wallDepth;
    float4 film=0;
    float2 filmUV=0;
    if(wallDepth>.1 && wallDepth<scene+.55*abs(invX)){
     for(int j=0;j<3;j++){
      float3 at=origin+worldRay*filmDepth;
      filmUV=float2(at.z-_FilmZMin,at.y-_FloorY)*_FilmGrid.z;
      film=wallSample(filmUV,side>0?1:0);
      filmDepth=wallDepth-abs(invX)*(.035+film.z*.82);
     }
    }
    uint wallSide=side>0?1:0;
    float3 receiver=origin+worldRay*scene;
    float2 wetUV=float2(receiver.z-_FilmZMin,receiver.y-_FloorY)*_FilmGrid.z;
    float wet=wallSample(wetUV,wallSide).w*(1-smoothstep(.015,.075,abs(wallX-receiver.x)));
    // A shallow puddle can be below the ray-marched isosurface threshold.
    // Render its floor contact from the same world-space density field.
    float floorWater=0, floorWet=0;
    float3 puddle=0;
    if(abs(receiver.y-_FloorY)<.035){
     float4 floorField=floorSample(receiver.xz);
     floorWater=smoothstep(.042,.35,floorField.x);
     if(floorWater>.005){
      float2 offset=float2(.055,0);
      float2 slope=float2(floorSample(receiver.xz-offset.xy).x-floorSample(receiver.xz+offset.xy).x,
                          floorSample(receiver.xz-offset.yx).x-floorSample(receiver.xz+offset.yx).x);
      float3 n=normalize(float3(slope.x,.52,slope.y));
      float3 r=reflect(normalize(worldRay),n);
      float2 shift=mul((float3x3)UNITY_MATRIX_V,n).xy*.003;
      puddle=SampleCameraColor(clamp(uv-shift,.001,.999))*float3(.48,.69,.77)
          +WaterLights(r,.12)*.53+float3(.045,.063,.075)*saturate(r.y);
     }
     floorWet=smoothstep(.02,.95,floorField.w*(1024.0/65535.0));
    }
    float filmCoverage=smoothstep(.32,1.42,film.x)*smoothstep(.004,.032,scene-filmDepth);
    // The film and volume overlap at the foot of the wall. Fade between them
    // at matching depths so the pool stays solid in front of the runoff.
    float4 volume=0;
    if(z>.01){
     volume=shadeVolume(origin,worldRay,scene,z,uv);
     float overlapsFilm=smoothstep(-.22,.035,z-filmDepth)
                       *smoothstep(.08,.32,filmUV.y/_FilmGrid.z);
     volume.a*=1-filmCoverage*overlapsFilm*.86;
     if(volume.a>.95)return volume;
    }
    // The reconstructed film owns nearby optical depth. Detached spray still
    // appears in front if supported by a separate, sufficiently dense surface.
    if(filmCoverage>.01){
     float4 above=wallSample(filmUV+float2(0,2),wallSide);
     float4 below=wallSample(filmUV-float2(0,2),wallSide);
     float dz=wallSample(filmUV+float2(2,0),wallSide).z-wallSample(filmUV-float2(2,0),wallSide).z;
     float3 normal=normalize(float3(-side,(above.z-below.z)*-4.5,-dz*4.5));
     float3 view=normalize(-worldRay);
     float fresnel=.021+.979*pow(1-saturate(dot(normal,view)),5);
      float scatter=1-exp(-film.x*(.08+film.y*.18));
     float light=saturate(.40+dot(normal,normalize(float3(-side,.85,.4)))*.61);
     float3 reflected=reflect(-view,normal);
     float highlight=pow(saturate(dot(reflected,normalize(float3(-side,.73,.42)))),23);
     float3 transmission=SampleCameraColor(uv,2.8)*exp(-film.x*.21);
      float3 color=lerp(transmission,float3(.24,.50,.61)*light,saturate(.60+scatter*.40));
      color=lerp(color,float3(.21,.43,.54)*light,fresnel*.58);
      color+=float3(.07,.19,.25)*highlight*scatter;
      float aerated=saturate(film.y);
      color+=WaterLights(reflected,aerated)*.62;
      float foamPattern=WaterNoise(filmUV*.65+float2(0,_Time.y*1.5));
      color=lerp(color,float3(.63,.78,.84),aerated*(.12+.55*smoothstep(.38,.84,foamPattern)));
      float alpha=filmCoverage*lerp(.70,.92,scatter);
     float outAlpha=volume.a+alpha*(1-volume.a);
     return float4((volume.rgb*volume.a+color*alpha*(1-volume.a))/max(.001,outAlpha),outAlpha);
    }
    float4 wetFilm=0;
    if(floorWet>.01)wetFilm=WetSurface(receiver.xz,floorWet,uv,normalize(-worldRay));
    if(z<.01||z>=scene){
     if(volume.a>.01)return volume;
     if(floorWater>.01){
      return float4(puddle,floorWater*.86);
     }
     if(wetFilm.a>.01)return wetFilm;
     if(wet>.01)return float4(SampleCameraColor(uv)*.69,wet*.78);
     discard;
    }

    clip(z-.01);
    float gap=scene-z;
    clip(gap);
    float3 sx=float3(z/_Viewport.z,0,0)+eye*slope(q,float2(3,0),z)*.66;
    float3 sy=float3(0,z/_Viewport.z,0)+eye*slope(q,float2(0,-3),z)*.66;
    float3 n=normalize(cross(sx,sy));
    float3 world=_WorldSpaceCameraPos+worldRay*z;
    float receiverHeight=_WorldSpaceCameraPos.y+worldRay.y*scene;
    float connected=smoothstep(.65,3.8,data.y);
    float aboveFloor=smoothstep(.13,.60,world.y-_FloorY);
    float churn=saturate(data.z/max(.01,data.y));
    // Require surrounding water at the same depth before a pixel can
    // render as an aerated sheet. Sparse droplets remain optically thin.
    int2 cell=int2(q+.5);
    float coherence=0;
    for(int j=0;j<4;j++){
     int2 offset=j<2?int2(1-2*j,0):int2(0,5-2*j);
     float3 neighbor=field(cell+offset*3);
     coherence+=smoothstep(.55,2.4,neighbor.y)*(1-smoothstep(.10,.36,abs(neighbor.x-z)));
    }
    coherence=smoothstep(.26,.82,coherence*.25);
    float wallContact=smoothstep(.08,.26,receiverHeight-_FloorY)*(1-smoothstep(.20,.85,gap));
    // Include proximity to the sidewalls so nearby geometry reads as contact.
    float wallDistance=min(world.x-_BoundsMin.x,_BoundsMax.x-world.x);
    float sideContact=1-smoothstep(.10,.70,wallDistance);
    float boundary=max(wallContact,sideContact);
    float impact=connected*coherence*max(boundary,aboveFloor*.58)*smoothstep(.025,.14,churn);
    float coverage=smoothstep(.32,1.7,data.y)*smoothstep(.0005,.014,gap);

    float3 N=mul((float3x3)UNITY_MATRIX_I_V,n);
    float3 Vw=normalize(-worldRay);
    float3 R=reflect(-Vw,N);
    float fresnel=.021+.979*pow(1-saturate(dot(N,Vw)),5);

    // Depth to the wall is an occlusion limit, not the optical thickness of
    // a folding sheet. Entrained air contributes a separate scattering column.
    float thickness=lerp(min(gap,data.y*.025),data.y*.055,impact);
    float airColumn=data.z*.27*coherence*connected;
    float scattering=1-exp(-airColumn-impact*2.8);
    float refractiveBody=smoothstep(4.3,10,data.y)*coherence*coherence;
    float distortion=min(.019,thickness*.065)*refractiveBody
                    *(1-max(impact,scattering))*(1-max(boundary*churn,aboveFloor*.78));
    float2 limit=_ScreenSize.zw*.5;
    float2 refractUV=clamp(uv-n.xy*distortion,limit,1-limit);
    if(LinearEyeDepth(SampleCameraDepth(refractUV),_ZBufferParams)<z)refractUV=uv;
    float3 behind=SampleCameraColor(refractUV,max(scattering,impact)*3.2);
    float3 absorption=exp(-float3(2.65,1.12,.64)*thickness);
    float3 through=behind*absorption+float3(.029,.085,.093)*(1-absorption);

    // The entrained bubbles share the shape of the impact, with a soft,
    // slightly brighter lip where a churning sheet thins into spray.
    float crest=smoothstep(1.0,2.4,data.y)*(1-smoothstep(3.2,8.0,data.y));
    float lift=smoothstep(.12,.55,world.y-_FloorY);
    float froth=crest*lift*smoothstep(.18,.60,churn)*scattering*coherence
                *(1-smoothstep(.12,.48,boundary));
    float sky=saturate(R.y*.5+.5);
    float3 scatterColor=lerp(float3(.075,.136,.153),float3(.22,.29,.31),sky);
    float3 env=lerp(float3(.038,.053,.061),float3(.31,.43,.48),saturate(R.y+.12));
    float3 liquid=lerp(through,scatterColor,scattering);
    liquid=lerp(liquid,env,fresnel*.66*connected*(1-scattering*.78));
    liquid=lerp(liquid,float3(.39,.44,.45),froth*.22);

    float opacity=coverage*lerp(.14,1,connected);
    opacity*=lerp(1,lerp(.36,1,connected),aboveFloor);
    // Keep isolated splats faint; the volume provides the actual liquid bulk.
    float sprayAlpha=max(opacity,coverage*max(scattering,impact))*.35*lerp(.16,1,smoothstep(.04,.14,world.y-_FloorY));
    float outAlpha=volume.a+sprayAlpha*(1-volume.a);
    float3 color=volume.rgb*volume.a+liquid*sprayAlpha*(1-volume.a);
    float puddleAlpha=floorWater*.86*(1-outAlpha);
    color+=puddle*puddleAlpha;
    outAlpha+=puddleAlpha;
    float markAlpha=wetFilm.a*(1-outAlpha);
    color+=wetFilm.rgb*markAlpha;
    outAlpha+=markAlpha;
    return float4(color/max(.001,outAlpha),outAlpha);
   }
   ENDHLSL
  }
 }
}
