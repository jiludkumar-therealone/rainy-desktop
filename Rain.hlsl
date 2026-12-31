cbuffer Frame : register(b0) {
    float2 extent;
    float clock, level;
    float2 pixel;
    float bin, wind;
    float storm, flash, floatCount, floatTop;
    float4 cutouts[16]; // box and pose per item, see Taskbar.Limit
};
Texture2D photo : register(t0);
Texture2D noiseMap : register(t1);
Texture2D waves : register(t2);
Texture2D drops : register(t3);
SamplerState linearClamp : register(s0);
SamplerState periodic : register(s1);

float4 Vertex(uint id : SV_VertexID) : SV_Position {
    return float4(id==1 ? 3:-1, id==2 ? -3:1, 0,1);
}
float4 surface(float x) {
    return waves.SampleLevel(linearClamp,float2(x/extent.x*(1-bin)+bin*.5,.5),0);
}
float3 samplePhoto(float2 p) {
    return photo.SampleLevel(linearClamp,p/extent,max(0,log2(pixel.y)*.82)).rgb;
}
float3 barRow(float4 box,float2 p) {
    float3 l=samplePhoto(float2(box.x-box.z,p.y));
    float3 r=samplePhoto(float2(box.x+box.z,p.y));
    return lerp(l,r,.5+.5*(p.x-box.x)/box.z);
}
float3 desktop(float2 p) {
    float3 color=samplePhoto(p);
    // Composite before refraction so the moving text and icons receive
    // the same light, tint and wave motion as their surroundings.
    [branch] if (floatCount>0 && p.y>=floatTop) {
        [loop] for (int i=0;i<(int)floatCount;i++) {
            float4 box=cutouts[2*i], pose=cutouts[2*i+1];
            [branch] if (all(abs(p-box.xy)<box.zw)) color=barRow(box,p);
            float2 v=p-pose.xy;
            float2 local=float2(dot(v,pose.zw),dot(v,float2(-pose.w,pose.z)));
            [branch] if (all(abs(local)<box.zw)) {
                float2 src=box.xy+local;
                float3 ink=samplePhoto(src);
                float3 delta=abs(ink-barRow(box,src));
                float mask=smoothstep(.025,.115,max(delta.r,max(delta.g,delta.b)));
                color=lerp(color,ink,mask);
            }
        }
    }
    return color;
}
float4 field(float2 p) { return noiseMap.SampleLevel(periodic,p,0); }

float4 Water(float4 position : SV_Position) : SV_Target {
    float2 p=position.xy*pixel;
    float4 front=surface(p.x);
    float depth=p.y-front.x;
    float wet=1-exp(-clock*.086);
    float3 dry=desktop(p)*lerp(1,float3(.79,.85,.91),wet)+wet*float3(.003,.009,.018);
    float3 overcast=1-smoothstep(0,1,storm)*float3(.19,.145,.095);
    float3 pulse=flash*float3(.115,.145,.19);
    dry*=overcast;
    dry+=(1-dry)*pulse;
    float aa=max(.75,pixel.y);
    [branch] if (depth < -4*aa) return float4(dry,1);

    // Two currents shear a pair of normal fields in opposite directions.
    float d=max(0,depth);
    float2 flow=p*float2(.00108,.0019)+clock*float2(.029,-.024);
    float2 swell=field(flow).rg-.5;
    float4 detail=field(p*float2(.0025,.0047)+swell*.061+clock*float2(-.045,.035));
    float2 normal=swell+.49*(detail.rg-.5);
    float skin=exp(-d*.024);
    float slope=front.y;
    float2 current=normal*float2(16,21)*(1+.42*skin)+float2(0,4+5*skin);
    float2 wave=skin*float2(11*slope, (front.x-extent.y+level)*1.3+front.w*3);
    float2 offset=current+wave;
    // Preserve the lively mirrored crest but greatly reduce transmission
    // displacement, especially shear from the rapidly changing wave slope.
    float3 through=desktop(p+current*(.21+.15*skin)+wave*.14)*overcast;
    float3 transmit=exp(-float3(.0029,.00139,.00086)*d);
    float3 deep=float3(.018,.194,.265);
    float3 water=lerp(deep,through*float3(.835,.947,.98),transmit);
    water+=float3(.0,.031,.045)*exp(-d*.004);

    // Refracted light, strongest where the two caustic networks intersect.
    float web=field(p*float2(.00126,.00204)+normal*.074+clock*float2(.011,.019)).b;
    float shimmer=(web*(.36+.85*detail.b)+.28*detail.b+.31*normal.y);
    water+=float3(.11,.268,.32)*shimmer*exp(-d*.0024);

    // The first few centimetres reflect the scene above the meniscus.
    float2 mirror=float2(p.x,front.x-d*.88)+offset*float2(.8,1.5);
    float facets=field(float2(.0018*p.x+.016*clock,.026*d-.083*clock)+normal*.052).r;
    mirror.y+=(facets-.5)*27;
    float3 reflected=desktop(mirror)*overcast*float3(.72,.88,.96)+float3(.07,.15,.18);
    water=lerp(water,reflected,skin*(.26+.36*facets));
    water+=skin*float3(.052,.115,.13)*(facets+.5*normal.y);
    water+=(1-saturate(water))*pulse*(.62+.43*shimmer)*exp(-d*.0015);
    float grain=field(p*float2(.091,.12)+clock*float2(.08,-.12)).a;
    float sparkle=saturate(.4+1.28*slope+normal.x+.5*front.w);
    float foam=saturate(front.z)*smoothstep(.39,.84,grain)*exp(-abs(depth-2)*.17);
    float crest=1-smoothstep(.32*aa,1.42*aa,abs(depth+.4));
    float rim=exp(-abs(depth-2.6)*.63);
    water*=1-.36*rim;
    float3 c=lerp(dry,water,smoothstep(-aa,.5*aa,depth));
    c+=float3(.19,.39,.44)*exp(-abs(depth)*.29)*(.54+sparkle);
    c=lerp(c,float3(.87,.985,1),saturate(crest*(.65+.48*sparkle)+foam*.83));
    return float4(c,1);
}

struct Sprite {
    float4 pos : SV_Position;
    float2 q : TEXCOORD0;
    nointerpolation float2 style : TEXCOORD1;
};
Sprite ParticleVertex(uint id : SV_VertexID) {
    Sprite o;
    int index=id/6;
    uint k=id%6;
    float2 q=float2(k==1 || k==4 || k==5 ? 1:-1, k==2 || k==3 || k==5 ? 1:-1);
    float4 box=drops.Load(int3(0,index,0));
    float4 info=drops.Load(int3(1,index,0));
    float2 side=float2(info.y,-info.x);
    float2 p=box.xy+q.x*side*box.z+q.y*info.xy*box.w;
    o.pos=float4(p/extent*float2(2,-2)+float2(-1,1),0,1);
    o.q=q; o.style=info.zw;
    return o;
}

float4 Particle(Sprite input) : SV_Target {
    float2 q=input.q;
    float a=input.style.x;
    int kind=(int)input.style.y;
    float2 p=input.pos.xy*pixel;
    float3 frost=float3(.81,.936,1);
    float3 tint=frost;
    float r=length(q);
    if (kind==0) {
        float core=saturate(1-abs(q.x)*1.34);
        float glint=saturate(1-abs(q.y-.67)*5);
        float light=core*(.62+.23*q.y+.36*glint);
        tint=lerp(float3(.035,.119,.18),frost,saturate(core*1.58));
        a*=(.13+light)*smoothstep(-1,-.16,q.y)*(1-smoothstep(.74,1,q.y));
    } else if (kind==3) {
        a*=saturate(1-r*r);
        tint=lerp(frost,float3(.024,.14,.18),smoothstep(-.14,.54,q.y));
    } else if (kind==5) {
        // Two thin, recurving lips and a lower translucent sheet.
        float u=abs(q.x);
        float arc=.58-1.48*u*u+.085*sin(14*q.x+3*a)+q.x*(.3-a*.48);
        float lip=exp(-abs(q.y-arc)*8);
        a*=(lip+.24*smoothstep(arc,arc+.29,q.y))*saturate((1-u)*5)*saturate((1-q.y)*6);
        tint=lerp(float3(.16,.51,.65),frost,lip);
    } else {
        float2 z=q;
        if (kind==4) z.x*=1+1.8*(1-smoothstep(.38,.92,q.y));
        r=length(z);
        float glint=saturate(1-2.2*length(z+float2(.28,.32)));
        float edge=smoothstep(.48,.77,r);
        float3 lens=samplePhoto(p-z*4)*.70+float3(.018,.067,.094);
        tint=lerp(lens,frost,saturate(glint*2+edge*(.47+.44*z.y)+(kind==1?.48:0)));
        a*=1-smoothstep(.67,1,r);
    }
    return float4(tint*a,a);
}
