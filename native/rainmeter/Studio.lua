-- KURO Studio: integrated playback header and output spectrum, Lua 5.1.
-- Loaded by dofile() inside the Unicode main script. UTF-8 without BOM.
local Studio={}
local COUNT=40
local function finite(n) return type(n)=='number' and n==n and n~=math.huge and n~=-math.huge end
local function clamp(n,a,b) return math.max(a,math.min(b,n)) end
local function round(n) return math.floor(n+0.5) end
local function clean(text,fallback)
 if type(text)~='string' then return fallback or '' end
 if #text>8192 then return fallback or '' end
 return (text:gsub('[%z\1-\31\127]',' '))
end
local function color(text,fallback)
 local r,g,b=tostring(text):match('^(%d+),(%d+),(%d+)$')
 if not r or tonumber(r)>255 or tonumber(g)>255 or tonumber(b)>255 then return fallback end
 return r..','..g..','..b
end
local function clock(value)
 value=finite(value) and math.max(0,math.floor(value)) or 0
 if value>=3600 then return string.format('%d:%02d:%02d',math.floor(value/3600),math.floor(value/60)%60,value%60) end
 return string.format('%d:%02d',math.floor(value/60),value%60)
end

function Studio.New(api,config)
 config=config or {}
 local self={};local s={ready=false,elapsed=0,lyricHeight=0,audioOn=false,hover='',inside=false,
  cache={},visibility={},measures={},bands={},drawnBands={},caps={},capAt=0,coverStamp=nil,
  coverChecks={},state=0,title='',artist='',trackKey='',duration=0,position=0,progress=0,
  accent=color(config.color,'242,243,247'),base=color(config.color,'242,243,247')}
 local function variable(name,default)
  return SKIN:GetVariable(name,tostring(default)) or tostring(default)
 end
 local function numeric(name,default,low,high)
  local n=tonumber(variable(name,default));return finite(n) and clamp(n,low,high) or default
 end
 local function enabled(name) return variable(name,1)~='0' end
 local opt={enabled=enabled('StudioEnabled'),cover=enabled('StudioCover'),controls=enabled('StudioControls'),
  progress=enabled('StudioProgress'),visualizer=enabled('StudioVisualizer'),background=numeric('StudioBackground',0,0,85),
  scale=numeric('StudioScale',100,60,125)/100,spectrumHeight=numeric('SpectrumHeight',48,24,100),
  gain=numeric('SpectrumGain',100,50,200)/100,smooth=numeric('SpectrumSmooth',70,20,90),
  width=finite(config.width) and clamp(config.width,360,1200) or 680,
  interval=finite(config.interval) and clamp(config.interval,1,100) or 16,
  font=clean(config.font,'Segoe UI')}
 -- Host width may be larger than the compact player when lyrics share a window.
 local hostWidth=finite(config.hostWidth) and math.max(opt.width,config.hostWidth) or opt.width
 local leftPad=math.max(0,round((hostWidth-opt.width)/2))
 -- The lyric host keeps the single fetch engine while a separate native
 -- Player window owns the Studio header. Do not mutate the user's preference.
 if type(config.enabled)=='boolean' then opt.enabled=config.enabled end
 local set=function(name,key,value)
  value=tostring(value);s.cache[name]=s.cache[name] or {}
  if s.cache[name][key]~=value then s.cache[name][key]=value;api.set(name,key,value) end
 end
 local show=function(name,visible)
  if s.visibility[name]~=visible then s.visibility[name]=visible;api.show(name,visible) end
 end
 local function read(name)
  local m=s.measures[name]
  if m==nil then
   local ok,result=pcall(function() return api.getMeasure and api.getMeasure(name) or SKIN:GetMeasure(name) end)
   m=ok and result or false;s.measures[name]=m
  end
  if not m then return 0 end
  local n=m:GetValue();return finite(n) and n or 0
 end
 local function rect(x,y,w,h,r,fill,stroke,sw)
  return string.format('Rectangle %.2f,%.2f,%.2f,%.2f,%.2f | Fill Color %s | StrokeWidth %.2f | Stroke Color %s',
   x,y,math.max(0,w),math.max(0,h),math.max(0,r),fill,sw or 0,stroke or '0,0,0,0')
 end
 local function line(x1,y1,x2,y2,c,weight)
  return string.format('Line %.2f,%.2f,%.2f,%.2f | StrokeWidth %.2f | Stroke Color %s',x1,y1,x2,y2,weight or 1.6,c)
 end
 local function position(name,x,y,w,h)
  set(name,'X',round(x+(name=='StudioCover' and 0 or leftPad)));set(name,'Y',round(y));set(name,'W',math.ceil(w));set(name,'H',math.ceil(h))
 end
 local layout={width=opt.width,pad=24,header=0,coverSize=round(88*opt.scale),controlSize=round(40*opt.scale),buttons={}}
 if opt.enabled then
  local y=12
  if opt.visualizer then
   layout.spectrumWidth=math.min(opt.width-48,480*opt.scale)
   layout.spectrumX=(opt.width-layout.spectrumWidth)/2;layout.spectrumY=y
   layout.spectrumHeight=round(opt.spectrumHeight*opt.scale)
   y=y+layout.spectrumHeight+14
  end
  layout.metaY=y;layout.metaHeight=opt.cover and layout.coverSize or round(64*opt.scale)
  layout.textX=opt.cover and (24+layout.coverSize+20) or 24
  layout.textWidth=opt.width-layout.textX-24
  y=y+layout.metaHeight
  if opt.controls then
   y=y+8;layout.controlsY=y
   local span=math.min(opt.width-48,260*opt.scale)
   for i,name in ipairs({'Shuffle','Previous','PlayPause','Next','Repeat'}) do
    layout.buttons[name]={x=opt.width/2-span/2+(i-1)*(span-layout.controlSize)/4,y=y,
      w=layout.controlSize,h=layout.controlSize}
   end
   y=y+layout.controlSize
  end
  if opt.progress then
   y=y+10;layout.seekX=24;layout.seekY=y;layout.seekWidth=opt.width-48;layout.seekHeight=18
   layout.timeY=y+20;y=y+38
  end
  layout.header=math.ceil(y+16)
 end
 for i=1,COUNT do s.bands[i]=0;s.drawnBands[i]=-1 end
 local meters={'StudioPanel','StudioSpectrum','StudioCoverFrame','StudioCoverMask','StudioCover',
  'StudioCoverFallback','StudioArtist','StudioTitle','StudioShuffle','StudioPrevious','StudioPlayPause',
  'StudioNext','StudioRepeat','StudioRepeatOne','StudioSeek','StudioElapsed','StudioRemaining'}
 local capabilities={PlayPause='StudioCanPlay',Previous='StudioCanPrevious',Next='StudioCanNext',
  Seek='StudioCanSeek',Shuffle='StudioCanShuffle',Repeat='StudioCanRepeat'}
 local function controlColor(name)
  local active=(name=='Shuffle' and s.shuffle==1) or (name=='Repeat' and s.repeatMode>0)
  local alpha=s.caps[name] and 235 or 65
  return (active and s.accent or s.base)..','..alpha
 end
 local function paintButton(name)
  if not opt.controls or not opt.enabled then return end
  local b=layout.buttons[name];local meter='Studio'..name
  local h=b.h;local scale=h/40;local c=controlColor(name)
  -- Alpha 1 preserves a full button hit surface while appearing transparent.
  local fill=name=='PlayPause' and (s.hover==name and 60 or 32) or (s.hover==name and s.caps[name] and 22 or 1)
  set(meter,'Shape',rect(0.5,0.5,h-1,h-1,name=='PlayPause' and h/2 or 10*scale,s.accent..','..fill))
  local function path(option,points)
   local chunks={}
   for i,p in ipairs(points) do chunks[#chunks+1]=(i==1 and '' or 'LineTo ')..string.format('%.2f,%.2f',p[1]*scale,p[2]*scale) end
   set(meter,option,table.concat(chunks,' | ')..' | ClosePath 1')
  end
  if name=='PlayPause' then
   if s.state==1 then
    set(meter,'Shape2',rect(14*scale,12*scale,4*scale,16*scale,1*scale,c))
    set(meter,'Shape3',rect(22*scale,12*scale,4*scale,16*scale,1*scale,c))
   else
    path('IconPath',{{15,11},{29,20},{15,29}})
    set(meter,'Shape2','Path IconPath | Fill Color '..c..' | StrokeWidth 0')
    set(meter,'Shape3',rect(0,0,0,0,0,'0,0,0,0'))
   end
  elseif name=='Previous' or name=='Next' then
   local isPrevious=name=='Previous'
   path('IconPath',isPrevious and {{27,12},{15,20},{27,28}} or {{13,12},{25,20},{13,28}})
   set(meter,'Shape2','Path IconPath | Fill Color '..c..' | StrokeWidth 0')
   local x=isPrevious and 12 or 28
   set(meter,'Shape3',line(x*scale,12*scale,x*scale,28*scale,c,2*scale))
  elseif name=='Shuffle' then
   set(meter,'IconPath',string.format('%.2f,%.2f | LineTo %.2f,%.2f | LineTo %.2f,%.2f | LineTo %.2f,%.2f',8*scale,12*scale,13*scale,12*scale,27*scale,28*scale,32*scale,28*scale))
   set(meter,'IconPath2',string.format('%.2f,%.2f | LineTo %.2f,%.2f | LineTo %.2f,%.2f | LineTo %.2f,%.2f',8*scale,28*scale,13*scale,28*scale,27*scale,12*scale,32*scale,12*scale))
   set(meter,'Shape2','Path IconPath | StrokeWidth '..(1.6*scale)..' | Stroke Color '..c..' | Fill Color 0,0,0,0')
   set(meter,'Shape3','Path IconPath2 | StrokeWidth '..(1.6*scale)..' | Stroke Color '..c..' | Fill Color 0,0,0,0')
   set(meter,'Shape4',line(28*scale,8*scale,32*scale,12*scale,c,1.6*scale))
   set(meter,'Shape5',line(28*scale,16*scale,32*scale,12*scale,c,1.6*scale))
   set(meter,'Shape6',line(28*scale,24*scale,32*scale,28*scale,c,1.6*scale))
   set(meter,'Shape7',line(28*scale,32*scale,32*scale,28*scale,c,1.6*scale))
  else
   set(meter,'IconPath',string.format('%.2f,%.2f | LineTo %.2f,%.2f | LineTo %.2f,%.2f | LineTo %.2f,%.2f',9*scale,19*scale,9*scale,12*scale,30*scale,12*scale,30*scale,19*scale))
   set(meter,'IconPath2',string.format('%.2f,%.2f | LineTo %.2f,%.2f | LineTo %.2f,%.2f | LineTo %.2f,%.2f',31*scale,22*scale,31*scale,29*scale,10*scale,29*scale,10*scale,22*scale))
   set(meter,'Shape2','Path IconPath | StrokeWidth '..(1.6*scale)..' | Stroke Color '..c..' | Fill Color 0,0,0,0')
   set(meter,'Shape3','Path IconPath2 | StrokeWidth '..(1.6*scale)..' | Stroke Color '..c..' | Fill Color 0,0,0,0')
   set(meter,'Shape4',line(26*scale,15*scale,30*scale,19*scale,c,1.6*scale))
   set(meter,'Shape5',line(34*scale,15*scale,30*scale,19*scale,c,1.6*scale))
   set(meter,'Shape6',line(6*scale,26*scale,10*scale,22*scale,c,1.6*scale))
   set(meter,'Shape7',line(14*scale,26*scale,10*scale,22*scale,c,1.6*scale))
  end
  set(meter,'MouseActionCursor',s.caps[name] and 1 or 0)
  local labels={PlayPause=s.state==1 and 'Tạm dừng' or 'Phát nhạc',Previous='Bài trước',Next='Bài tiếp theo',Shuffle='Phát ngẫu nhiên',Repeat='Lặp lại'}
  local tip=labels[name]
  if not s.caps[name] then tip=tip..' — trình phát chưa hỗ trợ' end
  if name=='Repeat' and s.caps[name] then tip=tip..(s.repeatMode==1 and ': một bài' or s.repeatMode==2 and ': danh sách' or ': đang tắt') end
  if name=='Shuffle' and s.caps[name] then tip=tip..(s.shuffle==1 and ': đang bật' or ': đang tắt') end
  set(meter,'ToolTipText',tip)
 end
 local function paintProgress()
  if not opt.enabled or not opt.progress then return end
  local w=layout.seekWidth;local x=clamp(s.progress/100,0,1)*w
  local alpha=s.duration>0 and 225 or 70
  set('StudioSeek','Shape',rect(0,7,w,3,1.5,s.base..',45'))
  set('StudioSeek','Shape2',rect(0,7,x,3,1.5,s.accent..','..alpha))
  local knob=s.inside or s.hover=='Seek'
  set('StudioSeek','Shape3',string.format('Ellipse %.2f,8.50,%.2f,%.2f | Fill Color %s,%d | StrokeWidth 0',
   clamp(x,3,w-3),knob and 3 or 0,knob and 3 or 0,s.accent,s.duration>0 and 255 or 0))
  set('StudioSeek','Shape4',rect(0,0,w,layout.seekHeight,0,'0,0,0,1'))
  set('StudioSeek','MouseActionCursor',s.caps.Seek and s.duration>0 and 1 or 0)
  set('StudioSeek','ToolTipText',s.caps.Seek and s.duration>0 and 'Bấm trên thanh để tua' or 'Trình phát chưa hỗ trợ tua bài này')
  set('StudioElapsed','Text',s.duration>0 and clock(s.position) or '0:00')
  set('StudioRemaining','Text',s.duration>0 and ('−'..clock(math.max(0,s.duration-s.position))) or '−0:00')
 end
 local function paintPanel()
  local total=layout.header+s.lyricHeight
  position('StudioPanel',0,0,opt.width,total)
  set('StudioPanel','Shape',rect(0.5,0.5,opt.width-1,total-1,22,'15,14,20,'..round(opt.background*2.55),s.accent..','..round(opt.background*.7),1))
 end
 local function paintSpectrum(force)
  if not opt.visualizer or not opt.enabled then return end
  local gap=math.max(2,2.5*opt.scale)
  local width=(layout.spectrumWidth-gap*(COUNT-1))/COUNT
  local h=layout.spectrumHeight
  for i=1,COUNT do
   local value=round(s.bands[i]);local key=i==1 and 'Shape' or 'Shape'..i
   if force or value~=s.drawnBands[i] then
    s.drawnBands[i]=value
    set('StudioSpectrum',key,rect((i-1)*(width+gap),h-value,width,value,math.min(width/2,value/2),s.accent..','..(value>0 and 215 or 0)))
   end
  end
 end
 local function audio(on)
  if s.audioOn==on then return end
  s.audioOn=on
  api.bang(on and '!EnableMeasureGroup' or '!DisableMeasureGroup','StudioAudioGroup')
 end
 local function nativeCommand(name,arg)
 local app=os.getenv('LOCALAPPDATA')
 if not app or app=='' then return false end
 local path=app..'\\KURO-Lyrics\\native-command.txt'
 local f=io.open(path,'wb')
 if not f then return false end
 if name=='Seek' then f:write(name..'|'..tostring(arg or 0)) else f:write(name) end
 f:close();return true
end
local function pollCapabilities()
  if s.elapsed<s.capAt then return end
  s.capAt=s.elapsed+125
  local changed=false
  for action,measure in pairs(capabilities) do
   local value
   if config.native then value=(action=='PlayPause' or action=='Previous' or action=='Next' or action=='Seek')
   else value=read(measure)>=1 end
   if s.caps[action]~=value then s.caps[action]=value;changed=true end
  end
  local shuffle=read('StudioShuffleState')==1 and 1 or 0
  local repeatMode=read('StudioRepeatState');repeatMode=repeatMode==1 and 1 or repeatMode==2 and 2 or 0
  if s.shuffle~=shuffle or s.repeatMode~=repeatMode then s.shuffle=shuffle;s.repeatMode=repeatMode;changed=true end
  if changed then
   for name in pairs(layout.buttons) do paintButton(name) end
   show('StudioRepeatOne',opt.controls and s.repeatMode==1 and s.caps.Repeat)
   paintProgress()
  end
 end
 function self:HeaderHeight() return layout.header end
 function self:Ready(lyricHeight)
  s.lyricHeight=finite(lyricHeight) and math.max(0,lyricHeight) or 320
  if not opt.enabled then
   if not s.ready then
    for _,name in ipairs(meters) do show(name,false) end
    api.bang('!DisableMeasureGroup','StudioAudioGroup');api.bang('!DisableMeasureGroup','StudioCapabilities')
    s.ready=true
   end
   return
  end
  paintPanel();show('StudioPanel',opt.background>0)
  if s.ready then return end
  s.ready=true
  api.bang('!EnableMeasureGroup','StudioCapabilities')
  if opt.visualizer then
   position('StudioSpectrum',layout.spectrumX,layout.spectrumY,layout.spectrumWidth,layout.spectrumHeight)
   paintSpectrum(true)
  end
  show('StudioSpectrum',opt.visualizer)
  local c=layout.coverSize;local cy=layout.metaY
  position('StudioCoverFrame',24,cy,c,c);position('StudioCoverMask',24,cy,c,c)
  set('StudioCoverFrame','Shape',rect(0.5,0.5,c-1,c-1,12*opt.scale,'25,24,32,235',s.accent..',48',1))
  set('StudioCoverMask','Shape',rect(0,0,c,c,12*opt.scale,'255,255,255,255'))
  position('StudioCover',0,0,c,c)
  position('StudioCoverFallback',24,cy,c,c)
  set('StudioCoverFallback','Text','♪');set('StudioCoverFallback','FontSize',32*opt.scale)
  set('StudioCoverFallback','FontColor',s.accent..',130')
  set('StudioCoverFallback','X',leftPad+24+c/2);set('StudioCoverFallback','Y',cy+c/2)
  show('StudioCoverFrame',opt.cover);show('StudioCoverMask',opt.cover);show('StudioCoverFallback',opt.cover);show('StudioCover',false)
  local center=cy+layout.metaHeight/2
  position('StudioArtist',layout.textX,center-28*opt.scale,layout.textWidth,24*opt.scale)
  position('StudioTitle',layout.textX,center-3*opt.scale,layout.textWidth,42*opt.scale)
  set('StudioArtist','FontFace',opt.font);set('StudioArtist','FontSize',10.5*opt.scale);set('StudioArtist','FontColor',s.base..',150')
  set('StudioTitle','FontFace',opt.font);set('StudioTitle','FontSize',21*opt.scale);set('StudioTitle','FontColor',s.base..',250')
  show('StudioArtist',true);show('StudioTitle',true)
  for name,b in pairs(layout.buttons) do position('Studio'..name,b.x,b.y,b.w,b.h);show('Studio'..name,true) end
  if not opt.controls then for _,n in ipairs({'Shuffle','Previous','PlayPause','Next','Repeat'}) do show('Studio'..n,false) end end
  if opt.controls then
   local b=layout.buttons.Repeat
   position('StudioRepeatOne',b.x+b.w/2,b.y+b.h/2,b.w,16*opt.scale)
   set('StudioRepeatOne','FontSize',6.5*opt.scale);set('StudioRepeatOne','FontColor',s.accent..',240')
  end
  show('StudioRepeatOne',false)
  if opt.progress then
   position('StudioSeek',layout.seekX,layout.seekY,layout.seekWidth,layout.seekHeight)
   position('StudioElapsed',24,layout.timeY,100,18)
   position('StudioRemaining',opt.width-24,layout.timeY,100,18)
   set('StudioElapsed','FontColor',s.base..',130');set('StudioRemaining','FontColor',s.base..',130')
  end
  for _,n in ipairs({'StudioSeek','StudioElapsed','StudioRemaining'}) do show(n,opt.progress) end
  s.shuffle=0;s.repeatMode=0
  pollCapabilities()
  for name in pairs(layout.buttons) do paintButton(name) end
  paintProgress()
 end
 self.Resize=self.Ready
 function self:Update(snapshot)
  if not s.ready then self:Ready(320) end
  if not opt.enabled then return end
  snapshot=type(snapshot)=='table' and snapshot or {}
  s.elapsed=s.elapsed+opt.interval
  local state=snapshot.state==1 and 1 or snapshot.state==2 and 2 or 0
  local title=clean(snapshot.title);local artist=clean(snapshot.artist)
  local trackKey=clean(snapshot.trackKey,title..'\31'..artist)
  local trackChanged=trackKey~=s.trackKey
  local stateChanged=state~=s.state
  s.state=state;s.title=title;s.artist=artist;s.trackKey=trackKey
  local source=clean(snapshot.player)
  set('StudioArtist','Text',title~='' and (artist~='' and artist or source~='' and source or 'Đang phát') or 'KURO / STUDIO')
  set('StudioTitle','Text',title~='' and title or 'Mở Spotify để nghe nhạc')
  set('StudioArtist','ToolTipText',artist)
  set('StudioTitle','ToolTipText',title~='' and title or 'Phát một bài để hiện ảnh bìa và điều khiển')
  if trackChanged then s.capAt=0 end
  pollCapabilities()
  if stateChanged then paintButton('PlayPause') end
  local nextAccent=color(snapshot.accent,s.base)
  local accentChanged=nextAccent~=s.accent
  if accentChanged then
   s.accent=nextAccent;paintPanel()
   set('StudioCoverFrame','Shape',rect(0.5,0.5,layout.coverSize-1,layout.coverSize-1,12*opt.scale,'25,24,32,235',s.accent..',48',1))
   set('StudioCoverFallback','FontColor',s.accent..',130')
   set('StudioRepeatOne','FontColor',s.accent..',240')
   for name in pairs(layout.buttons) do paintButton(name) end
  end
  if opt.cover then
   local path=clean(snapshot.cover);local address=clean(snapshot.coverAddress)
   if #path>4096 or path:match('^https?://') then path='' end
   local stamp=path..'\31'..address
   if stamp~=s.coverStamp or trackChanged then
    s.coverStamp=stamp;s.coverPath=path
    set('StudioCover','ImageName',path)
    -- The placeholder stays underneath the image. A missing or delayed cover
    -- file therefore leaves a useful fallback instead of an empty rectangle.
    show('StudioCover',path~='');show('StudioCoverFallback',true)
    if path~='' then
     if api.dirty then api.dirty('StudioCover') end
     s.coverChecks={s.elapsed+250,s.elapsed+1000,s.elapsed+2500}
    else s.coverChecks={} end
   end
   if s.coverChecks[1] and s.elapsed>=s.coverChecks[1] then
    table.remove(s.coverChecks,1)
    if api.dirty then api.dirty('StudioCover') end
   end
  end
  local duration=title~='' and finite(snapshot.duration) and clamp(snapshot.duration,0,86400) or 0
  local positionValue=finite(snapshot.position) and clamp(snapshot.position,0,duration) or 0
  s.duration=duration;s.position=positionValue
  -- Pixel quantization avoids rewriting the progress shape below display resolution.
  local pixels=opt.progress and round((duration>0 and positionValue/duration or 0)*layout.seekWidth) or 0
  local progress=opt.progress and pixels/layout.seekWidth*100 or 0
  s.progress=progress
  paintProgress()
  audio(opt.visualizer and state==1 and title~='')
  if opt.visualizer then
   local decay=80+opt.smooth*4
   for i=1,COUNT do
    local raw=s.audioOn and clamp(read(string.format('StudioBand%02d',i-1)),0,1) or 0
    local target=math.sqrt(clamp(raw*opt.gain,0,1))*layout.spectrumHeight
    local tau=target>s.bands[i] and 28 or decay
    local value=s.bands[i]+(target-s.bands[i])*(1-math.exp(-opt.interval/tau))
    if target==0 and value<0.18 then value=0 end
    s.bands[i]=value
   end
   paintSpectrum(accentChanged)
  end
 end
 function self:Hover(on)
  local inside=on==1 or on==true
  if s.inside==inside then return end
  s.inside=inside
  if not inside and s.hover~='' then
   local old=s.hover;s.hover='';if layout.buttons[old] then paintButton(old) end
  end
  paintProgress()
 end
 function self:Action(name,arg)
  if not opt.enabled or not s.ready then return false end
  if name=='Noop' then return false end
  if name=='Hover' then
   local nextHover=type(arg)=='string' and (layout.buttons[arg] or arg=='Seek') and arg or ''
   if nextHover~=s.hover then
    local old=s.hover;s.hover=nextHover
    if layout.buttons[old] then paintButton(old) end
    if layout.buttons[nextHover] then paintButton(nextHover) end
    paintProgress()
   end
   return true
  end
  -- Read capability again on the click, not only the periodic visual refresh.
  local measure=capabilities[name]
  if not measure or (not config.native and read(measure)<1) or (config.native and not s.caps[name]) then return false end
  if config.native then
   if name=='Seek' and (not finite(tonumber(arg)) or s.duration<=0) then return false end
   return nativeCommand(name,arg)
  end
  if name=='Seek' then
   if not opt.progress or s.duration<=0 then return false end
   local percent=tonumber(arg)
   if not finite(percent) then return false end
   api.bang('!CommandMeasure','MeasureTitle','SetPosition '..round(clamp(percent,0,100)))
  else
   if not opt.controls then return false end
   api.bang('!CommandMeasure','MeasureTitle',name)
  end
  return true
 end
 function self:GetState()
  local levels={};for i=1,COUNT do levels[i]=round(s.bands[i]) end
  return {enabled=opt.enabled,headerHeight=layout.header,totalHeight=layout.header+s.lyricHeight,
   layout=layout,audioOn=s.audioOn,state=s.state,title=s.title,artist=s.artist,progress=s.progress,
   position=s.position,duration=s.duration,accent=s.accent,coverPath=s.coverPath or '',
   coverChecks=#s.coverChecks,bands=levels,caps=s.caps,hover=s.hover,ready=s.ready}
 end
 return self
end

return Studio
