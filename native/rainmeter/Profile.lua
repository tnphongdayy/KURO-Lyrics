-- KURO 2.1 shared helpers. Lua 5.1; load this ASCII/UTF-8 no-BOM module
-- from the UTF-16 Rainmeter Engine/Menu script with dofile().
-- This module reads metadata and offsets. It never changes any user file.
local Profile = {}
local UTF8_BOM = '\239\187\191'
local MAX_JSON = 2 * 1024 * 1024
local MAX_INI = 1024 * 1024
local NULL = {}
Profile.Null = NULL

local function finite(value)
 return type(value)=='number' and value==value and value~=math.huge and value~=-math.huge
end
local function clamp(value,low,high) return math.max(low,math.min(high,value)) end
local function trim(value) return (value:gsub('^%s+',''):gsub('%s+$','')) end
local function stripBom(value) return (value:gsub('^'..UTF8_BOM,'')) end
local function validId(id)
 return type(id)=='string' and #id==22 and id:match('^[A-Za-z0-9]+$')~=nil
end
local function utf8(codepoint)
 if codepoint<=0x7f then return string.char(codepoint) end
 if codepoint<=0x7ff then
  return string.char(0xc0+math.floor(codepoint/64),0x80+codepoint%64)
 end
 if codepoint<=0xffff then
  return string.char(0xe0+math.floor(codepoint/4096),
      0x80+math.floor(codepoint/64)%64,0x80+codepoint%64)
 end
 return string.char(0xf0+math.floor(codepoint/262144),
     0x80+math.floor(codepoint/4096)%64,0x80+math.floor(codepoint/64)%64,
     0x80+codepoint%64)
end

-- Returns a decoded JSON value or nil,error. JSON null is Profile.Null.
-- Strict escaping, numeric syntax, duplicate keys, depth and size bounds avoid
-- accidental identity matches from malformed/stale data. No code is evaluated.
function Profile.DecodeJson(input)
 if type(input)~='string' or #input>MAX_JSON then return nil,'size' end
 input=stripBom(input)
 local cursor,length,nodes=1,#input,0
 local function fail() error('json',0) end
 local function skip()
  while cursor<=length do
   local b=input:byte(cursor)
   if b==32 or b==9 or b==10 or b==13 then cursor=cursor+1 else return end
  end
 end
 local function hex4()
  local digits=input:sub(cursor,cursor+3)
  if #digits~=4 or not digits:match('^[0-9a-fA-F]+$') then fail() end
  cursor=cursor+4
  return tonumber(digits,16)
 end
 local function parseString()
  if input:sub(cursor,cursor)~='"' then fail() end
  cursor=cursor+1
  local chunks={}
  local start=cursor
  while cursor<=length do
   local b=input:byte(cursor)
   if b==34 then
    chunks[#chunks+1]=input:sub(start,cursor-1)
    cursor=cursor+1
    return table.concat(chunks)
   elseif b==92 then
    chunks[#chunks+1]=input:sub(start,cursor-1)
    cursor=cursor+1
    local escape=input:sub(cursor,cursor)
    cursor=cursor+1
    local simple={['"']='"',['\\']='\\',['/']='/',b='\b',f='\f',n='\n',r='\r',t='\t'}
    if simple[escape] then chunks[#chunks+1]=simple[escape]
    elseif escape=='u' then
     local code=hex4()
     if code>=0xd800 and code<=0xdbff then
      if input:sub(cursor,cursor+1)~='\\u' then fail() end
      cursor=cursor+2
      local second=hex4()
      if second<0xdc00 or second>0xdfff then fail() end
      code=0x10000+(code-0xd800)*1024+second-0xdc00
     elseif code>=0xdc00 and code<=0xdfff then fail() end
     chunks[#chunks+1]=utf8(code)
    else fail() end
    start=cursor
   elseif b<32 then fail()
   else cursor=cursor+1 end
  end
  fail()
 end
 local parseValue
 parseValue=function(depth)
  if depth>32 then fail() end
  nodes=nodes+1
  if nodes>120000 then fail() end
  skip()
  local first=input:sub(cursor,cursor)
  if first=='"' then return parseString() end
  if first=='{' then
   cursor=cursor+1;skip()
   local object={}
   if input:sub(cursor,cursor)=='}' then cursor=cursor+1;return object end
   while true do
    skip()
    local key=parseString()
    if object[key]~=nil then fail() end
    skip()
    if input:sub(cursor,cursor)~=':' then fail() end
    cursor=cursor+1
    object[key]=parseValue(depth+1)
    skip()
    local delimiter=input:sub(cursor,cursor);cursor=cursor+1
    if delimiter=='}' then return object end
    if delimiter~=',' then fail() end
   end
  elseif first=='[' then
   cursor=cursor+1;skip()
   local array={}
   if input:sub(cursor,cursor)==']' then cursor=cursor+1;return array end
   while true do
    array[#array+1]=parseValue(depth+1)
    skip()
    local delimiter=input:sub(cursor,cursor);cursor=cursor+1
    if delimiter==']' then return array end
    if delimiter~=',' then fail() end
   end
  elseif input:sub(cursor,cursor+3)=='true' then cursor=cursor+4;return true
  elseif input:sub(cursor,cursor+4)=='false' then cursor=cursor+5;return false
  elseif input:sub(cursor,cursor+3)=='null' then cursor=cursor+4;return NULL
  elseif first=='-' or first:match('%d') then
   local start=cursor
   if first=='-' then cursor=cursor+1 end
   local digit=input:sub(cursor,cursor)
   if digit=='0' then cursor=cursor+1
   elseif digit:match('[1-9]') then
    repeat cursor=cursor+1 until not input:sub(cursor,cursor):match('%d')
   else fail() end
   if input:sub(cursor,cursor)=='.' then
    cursor=cursor+1
    if not input:sub(cursor,cursor):match('%d') then fail() end
    repeat cursor=cursor+1 until not input:sub(cursor,cursor):match('%d')
   end
   if input:sub(cursor,cursor):match('[eE]') then
    cursor=cursor+1
    if input:sub(cursor,cursor):match('[+-]') then cursor=cursor+1 end
    if not input:sub(cursor,cursor):match('%d') then fail() end
    repeat cursor=cursor+1 until not input:sub(cursor,cursor):match('%d')
   end
   local number=tonumber(input:sub(start,cursor-1))
   if not finite(number) then fail() end
   return number
  end
  fail()
 end
 local ok,result=pcall(function()
  local value=parseValue(0)
  skip()
  if cursor<=length then fail() end
  return value
 end)
 if not ok then return nil,'invalid' end
 return result
end

local function readBounded(path,maximum)
 local file,_,code=io.open(path,'rb')
 if not file then return nil,code==2 and 'missing' or 'invalid' end
 local ok,text=pcall(function() return file:read(maximum+1) end)
 file:close()
 if not ok or type(text)~='string' or #text>maximum then return nil,'invalid' end
 return text
end
local function normalized(value)
 if type(value)~='string' or #value>8192 or value:find('%z') then return nil end
 -- Fold ASCII letters only; never case-convert individual UTF-8 bytes.
 return (trim(value:gsub('[\r\n\t]',' '):gsub(' +',' ')):gsub('[A-Z]',string.lower))
end
local function artistMatches(snapshot,artist)
 local target=normalized(artist)
 if not target or target=='' then return false end
 if normalized(snapshot.artist)==target then return true end
 if type(snapshot.artists)=='table' then
  -- WNP may expose only the primary artist while the bridge joins all artists.
  if normalized(snapshot.artists[1])==target then return true end
  local names={}
  for i=1,math.min(#snapshot.artists,32) do
   if type(snapshot.artists[i])~='string' then return false end
   names[#names+1]=snapshot.artists[i]
  end
  if normalized(table.concat(names,', '))==target then return true end
 end
 return false
end
local function fresh(received,now,maxAge)
 if type(received)~='string' or #received>40 or not finite(now) then return false end
 local date,ending=received:match('^(%d%d%d%d%-%d%d%-%d%dT%d%d:%d%d:%d%d)(.*)$')
 if not date or not (ending=='Z' or ending:match('^%.%d+Z$')) then return false end
 local age=tonumber(maxAge) or 15
 if not finite(age) or age<5 or age>900 then age=15 end
 local ok,old,new=pcall(function()
  return os.date('!%Y-%m-%dT%H:%M:%S',now-age),os.date('!%Y-%m-%dT%H:%M:%S',now+5)
 end)
 return ok and type(old)=='string' and type(new)=='string' and date>=old and date<=new
end

-- now is a numeric Unix epoch (seconds). Omitting it uses os.time().
function Profile.ResolveTrack(snapshot,title,artist,duration,now,maxAge)
 if type(snapshot)~='table' then return nil end
 local uri=snapshot.uri
 local id=type(uri)=='string' and uri:match('^spotify:track:([A-Za-z0-9]+)$') or nil
 if not validId(id) then return nil end
 local statuses={OK=true,LOADING=true,NOT_FOUND=true,ERROR=true,
                 UNSYNCED=true,UNSUPPORTED=true,TIMEOUT=true}
 if not statuses[snapshot.status] then return nil end
 if not fresh(snapshot.received,now or os.time(),maxAge) then return nil end
 local wanted=normalized(title)
 if not wanted or wanted=='' or normalized(snapshot.title)~=wanted then return nil end
 if not artistMatches(snapshot,artist) then return nil end
 local nativeDuration=tonumber(duration)
 local bridgeDuration=tonumber(snapshot.durationMs)
 if finite(nativeDuration) and nativeDuration>0 and finite(bridgeDuration) and bridgeDuration>0 then
  if math.abs(nativeDuration-bridgeDuration/1000)>3 then return nil end
 end
 return {uri=uri,id=id,title=snapshot.title,
         artist=type(snapshot.artist)=='string' and snapshot.artist or artist}
end

function Profile.ReadTrack(title,artist,duration)
 local appData=os.getenv('LOCALAPPDATA')
 if type(appData)~='string' or appData=='' then return nil end
 local text=readBounded(appData..'\\KURO-Lyrics\\current.json',MAX_JSON)
 if not text then return nil end
 local snapshot=Profile.DecodeJson(text)
 return Profile.ResolveTrack(snapshot,title,artist,duration,os.time())
end

-- Windows INI names are case-insensitive; Spotify IDs are not. Hex encoding
-- keeps the full identity distinct even for IDs differing only in letter case.
function Profile.OffsetKey(id)
 if not validId(id) then return nil end
 return 'T'..(id:gsub('.',function(character) return string.format('%02X',character:byte()) end))
end

local function decodeIni(text)
 if text:sub(1,2)=='\255\254' then
  if #text%2~=0 then return nil end
  local out,cursor={},3
  while cursor<=#text do
   local lo,hi=text:byte(cursor,cursor+1)
   local code=lo+hi*256
   cursor=cursor+2
   if code>=0xd800 and code<=0xdbff then
    if cursor>#text then return nil end
    lo,hi=text:byte(cursor,cursor+1)
    local second=lo+hi*256
    cursor=cursor+2
    if second<0xdc00 or second>0xdfff then return nil end
    code=0x10000+(code-0xd800)*1024+second-0xdc00
   elseif code>=0xdc00 and code<=0xdfff then return nil end
   out[#out+1]=utf8(code)
  end
  return table.concat(out)
 end
 if text:sub(1,2)=='\254\255' or text:find('%z') then return nil end
 return stripBom(text)
end

function Profile.ReadOffset(resources,id)
 local wanted=Profile.OffsetKey(id)
 if not wanted or type(resources)~='string' or resources=='' then return nil,'invalid' end
 local text,reason=readBounded(resources..'TrackOffsets.ini',MAX_INI)
 if not text then return nil,reason end
 text=decodeIni(text)
 if not text then return nil,'invalid' end
 local inside=false
 for line in text:gmatch('[^\r\n]+') do
  local section=line:match('^%s*%[([^%]]+)%]%s*$')
  if section then inside=trim(section):lower()=='offsets'
  elseif inside then
   local key,value=line:match('^%s*([^;#=][^=]*)=(.*)$')
   if key and trim(key):upper()==wanted then
    value=trim(value)
    if value=='default' then return nil,'default' end
    if not value:match('^[+-]?%d+%.?%d*$') then return nil,'invalid' end
    local offset=tonumber(value)
    if not finite(offset) or offset< -5 or offset>5 then return nil,'invalid' end
    return offset,'value'
   end
  end
 end
 return nil,'missing'
end

function Profile.ParsePalette(text,requestId)
 if type(text)~='string' or #text>4096 or type(requestId)~='string' or
    #requestId<1 or #requestId>96 or not requestId:match('^[A-Za-z0-9_-]+$') then return nil end
 text=stripBom(text):gsub('\r\n','\n')
 local header,id,status,pixels=text:match('^([^\n]+)\n([^\n]+)\n([^\n]+)\n([^\n]+)\n?$')
 if header~='KURO_PALETTE_V1' or id~=requestId or status~='OK' then return nil end
 if #pixels<8 or #pixels>2048 or #pixels%8~=0 or not pixels:match('^[A-Fa-f0-9]+$') then return nil end
 local samples={}
 for index=1,#pixels,8 do
  samples[#samples+1]={a=tonumber(pixels:sub(index,index+1),16),
      r=tonumber(pixels:sub(index+2,index+3),16),
      g=tonumber(pixels:sub(index+4,index+5),16),
      b=tonumber(pixels:sub(index+6,index+7),16)}
 end
 return samples
end

local function baseColor(value)
 local r,g,b
 if type(value)=='string' then
  r,g,b=value:match('^%s*(%d+)%s*,%s*(%d+)%s*,%s*(%d+)%s*$')
 end
 r,g,b=tonumber(r),tonumber(g),tonumber(b)
 if not r or r>255 or g>255 or b>255 then return {242,243,247} end
 return {r,g,b}
end
local function csv(color)
 return string.format('%d,%d,%d',color[1],color[2],color[3])
end
local function hsv(r,g,b)
 local maximum,minimum=math.max(r,g,b),math.min(r,g,b)
 local delta=maximum-minimum
 local hue=0
 if delta>0 then
  if maximum==r then hue=((g-b)/delta)%6
  elseif maximum==g then hue=(b-r)/delta+2
  else hue=(r-g)/delta+4 end
  hue=hue*60
 end
 return hue,maximum==0 and 0 or delta/maximum,maximum/255
end
local function pastel(hue)
 local sector=(hue/60)%6
 local chroma=.98*.32
 local x=chroma*(1-math.abs(sector%2-1))
 local low=.98-chroma
 local variants={{chroma,x,0},{x,chroma,0},{0,chroma,x},
                 {0,x,chroma},{x,0,chroma},{chroma,0,x}}
 local color=variants[math.floor(sector)+1]
 return {(color[1]+low)*255,(color[2]+low)*255,(color[3]+low)*255}
end

function Profile.Accent(samples,baseRGB,strength)
 local base=baseColor(baseRGB)
 strength=tonumber(strength)
 strength=finite(strength) and clamp(strength,0,100) or 55
 if strength==0 or type(samples)~='table' then return csv(base) end
 local bins,points,opaque={}, {},0
 for i=1,36 do bins[i]=0 end
 for index=1,math.min(#samples,256) do
  local point=samples[index]
  if type(point)=='table' then
   local a,r,g,b=point.a,point.r,point.g,point.b
   if finite(a) and finite(r) and finite(g) and finite(b) and
      a>=192 and a<=255 and r>=0 and r<=255 and g>=0 and g<=255 and b>=0 and b<=255 then
    opaque=opaque+1
    local hue,saturation,brightness=hsv(r,g,b)
    if saturation>=.15 and brightness>=.18 then
     local bin=math.floor(hue/10)%36+1
     local weight=(.25+.75*saturation)*(.35+.65*brightness)*(a/255)
     bins[bin]=bins[bin]+weight
     points[#points+1]={r=r,g=g,b=b,bin=bin,weight=weight}
    end
   end
  end
 end
 -- A tiny isolated logo on an otherwise neutral cover should not dominate it.
 if #points<math.max(3,math.ceil(opaque*.04)) then return csv(base) end
 local strongest=1
 for index=2,36 do if bins[index]>bins[strongest] then strongest=index end end
 local sum,r,g,b=0,0,0,0
 for _,point in ipairs(points) do
  local difference=math.abs(point.bin-strongest)
  if difference<=1 or difference==35 then
   sum=sum+point.weight
   r=r+point.r*point.weight;g=g+point.g*point.weight;b=b+point.b*point.weight
  end
 end
 if sum<=0 then return csv(base) end
 local hue=hsv(r/sum,g/sum,b/sum)
 local target=pastel(hue)
 for index=1,3 do base[index]=math.floor(base[index]+(target[index]-base[index])*strength/100+.5) end
 return csv(base)
end

return Profile
