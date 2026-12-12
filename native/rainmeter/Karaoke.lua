-- KURO karaoke timing, Lua 5.1 module. UTF-8 without BOM.
-- Line timestamps never become "real" word timestamps: estimated spans carry
-- their own timing label. Native rendering is handled by Engine.lua.
local K = {}
local MAX_INPUT, MAX_ROWS, MAX_LINE, MAX_WORDS = 2097152, 4096, 4096, 256
local BOM = '\239\187\191'
local function finite(x) return type(x)=='number' and x==x and x~=math.huge and x~=-math.huge end
local function clamp(x,a,b) return math.max(a,math.min(b,x)) end
local function timestamp(m,s)
 s=tonumber((s:gsub(',','.')));m=tonumber(m)
 if not finite(m) or not finite(s) or s<0 or s>=60 then return nil end
 local t=m*60+s
 return t<=86400 and t or nil
end

-- Strict UTF-8 iterator, with byte boundaries. Never cut Vietnamese combining
-- marks, emoji, or any other multi-byte scalar to estimate a span.
local function decode(text)
 local out={};local i=1
 while i<=#text do
  local b=text:byte(i);local n,cp
  if b<128 then n=1;cp=b
  elseif b>=194 and b<=223 then n=2;cp=b-192
  elseif b>=224 and b<=239 then n=3;cp=b-224
  elseif b>=240 and b<=244 then n=4;cp=b-240
  else return nil end
  if i+n-1>#text then return nil end
  for j=1,n-1 do
   local c=text:byte(i+j)
   if c<128 or c>191 then return nil end
   cp=cp*64+c-128
  end
  if n==2 and cp<128 or n==3 and cp<2048 or n==4 and cp<65536
     or cp>1114111 or cp>=55296 and cp<=57343 or cp==0 then return nil end
  out[#out+1]={cp=cp,first=i,last=i+n-1};i=i+n
 end
 return out
end
local function space(cp)
 return cp==32 or cp>=9 and cp<=13 or cp==160 or cp==5760
    or cp>=8192 and cp<=8202 or cp==8232 or cp==8233 or cp==8239
    or cp==8287 or cp==12288
end
local function combining(cp)
 return cp>=768 and cp<=879 or cp>=6832 and cp<=6911
    or cp>=7616 and cp<=7679 or cp>=8400 and cp<=8447
    or cp>=65024 and cp<=65039 or cp>=65056 and cp<=65071
    or cp==8204 or cp==8205
end
local function music(cp)
 return cp>=9833 and cp<=9839 or cp==127925 or cp==127926
end
local function punctuation(cp)
 return cp>=33 and cp<=47 or cp>=58 and cp<=64 or cp>=91 and cp<=96
    or cp>=123 and cp<=126 or cp>=8192 and cp<=8303
end
local function vocal(chars)
 for _,c in ipairs(chars) do
  if not space(c.cp) and not music(c.cp) and not punctuation(c.cp)
     and not combining(c.cp) then return true end
 end
 return false
end
local function whitespace(text)
 local chars=decode(text)
 if not chars then return false end
 for _,c in ipairs(chars) do if not space(c.cp) then return false end end
 return true
end

local bracket='%[(%d+):(%d+[.,]?%d*)%]'
local angle='<(%d+):(%d+[.,]?%d*)>'
local function parseBody(body)
 local pieces,cues={},{};local plainBytes=0;local at=1;local previous
 local invalid=false;local tagCount=0;local endTime
 while true do
  local first,last,m,sec=body:find(angle,at)
  if not first then
   local part=body:sub(at);pieces[#pieces+1]=part
   if previous then
    previous.text=part;previous.first=plainBytes+1;previous.last=plainBytes+#part
    cues[#cues+1]=previous
   end
   plainBytes=plainBytes+#part
   break
  end
  local time=timestamp(m,sec)
  local part=body:sub(at,first-1)
  if not time then
   -- Keep an invalid literal tag visible; do not treat it as a time cue.
   part=body:sub(at,last);invalid=true
   pieces[#pieces+1]=part;plainBytes=plainBytes+#part
   if previous then
    previous.text=(previous.text or '')..part
    previous.last=plainBytes
   end
   at=last+1
  else
   pieces[#pieces+1]=part
   if previous then
    previous.text=part;previous.first=plainBytes+1;previous.last=plainBytes+#part
    cues[#cues+1]=previous
   elseif not whitespace(table.concat(pieces)) then invalid=true end
   plainBytes=plainBytes+#part
   tagCount=tagCount+1
   if tagCount>MAX_WORDS+1 then invalid=true end
   previous={time=time};endTime=time;at=last+1
  end
 end
 local text=table.concat(pieces)
 -- A malformed time-looking token must not silently leave a partially trusted
 -- timing sequence. Literal angle brackets which are not times remain valid text.
 if text:find('<%d+:[^>]*>') then invalid=true end
 if not previous then return text,nil,nil,false,0 end
 local last=cues[#cues]
 if last and whitespace(last.text) then table.remove(cues) else endTime=nil end
 return text,cues,endTime,invalid,tagCount
end

function K.Parse(text)
 local rows={}
 if type(text)~='string' or #text>MAX_INPUT then return rows end
 text=text:gsub('^'..BOM,'')
 local offset=tonumber(text:match('%[[oO][fF][fF][sS][eE][tT]:%s*([+-]?%d+)%]')) or 0
 if not finite(offset) or math.abs(offset)>86400000 then offset=0 end
 offset=offset/1000
 for raw in text:gmatch('[^\r\n]+') do
  if #raw<=MAX_LINE then
   local times={}
   local body=raw:gsub(bracket,function(m,sec)
    local t=timestamp(m,sec)
    if t then times[#times+1]=t;return '' end
    return '['..m..':'..sec..']'
   end)
   if #times>0 then
    local words,cues,ending,invalid,tags=parseBody(body)
    if decode(words) then
     for _,t in ipairs(times) do
      if #rows>=MAX_ROWS then break end
      local row={time=t-offset,text=words,order=#rows+1,wordTagCount=tags,
                 invalidWordTiming=invalid}
      if cues and #cues<=MAX_WORDS then
       row.words={};local shift=t-times[1]-offset
       for _,cue in ipairs(cues) do
        row.words[#row.words+1]={time=cue.time+shift,text=cue.text,
                               first=cue.first,last=cue.last}
       end
       row.wordEnd=ending and ending+shift or nil
      end
      rows[#rows+1]=row
     end
    end
   end
  end
  if #rows>=MAX_ROWS then break end
 end
 table.sort(rows,function(a,b)
  return a.time==b.time and a.order<b.order or a.time<b.time
 end)
 return rows
end

local function tokens(text,chars)
 local out={};local token
 for _,c in ipairs(chars) do
  if space(c.cp) then
   if token then out[#out+1]=token;token=nil end
  else
   if not token then token={first=c.first,last=c.last,count=0} end
   token.last=c.last
   if not combining(c.cp) and not punctuation(c.cp) then token.count=token.count+1 end
  end
 end
 if token then out[#out+1]=token end
 if #out>MAX_WORDS then return nil end
 for _,t in ipairs(out) do
  t.text=text:sub(t.first,t.last);t.weight=clamp(0.65+0.12*t.count,0.65,1.8)
 end
 return out
end

local function exact(row,boundary)
 if row.invalidWordTiming or type(row.words)~='table' or #row.words==0
    or #row.words>MAX_WORDS then return nil end
 local out={};local previous=-math.huge;local cursor=1
 local explicitEnd=row.wordEnd or row.endTime
 if row.wordEnd~=nil and not finite(row.wordEnd) or row.endTime~=nil and not finite(row.endTime) then return nil end
 if explicitEnd and (not finite(explicitEnd) or explicitEnd<row.time or explicitEnd>86400) then return nil end
 for _,w in ipairs(row.words) do
  if type(w)~='table' then return nil end
  local first,last=w.first,w.last
  if first==nil and last==nil and type(w.text)=='string' then
   first=cursor;last=cursor+#w.text-1
  end
  if not finite(w.time) or w.time<row.time-0.0001 or w.time<previous
     or w.time>86400 or explicitEnd and w.time>explicitEnd+0.0001
     or type(w.text)~='string' or not finite(first) or not finite(last)
     or first%1~=0 or last%1~=0 or first<1 or last<first-1 or last>#row.text
     or row.text:sub(first,last)~=w.text
     or w.endTime~=nil and (not finite(w.endTime) or w.endTime<w.time or w.endTime>86400
                     or explicitEnd and w.endTime>explicitEnd+0.0001) then return nil end
  if #out>0 and first~=out[#out].last+1 then return nil end
  if #out==0 and not whitespace(row.text:sub(1,first-1)) then return nil end
  cursor=last+1
  previous=w.time
  if w.text~='' then
   if #out>0 and out[#out].time==w.time then
    local p=out[#out]
    if p.suppliedEnd or w.endTime then return nil end
    p.last=last;p.text=row.text:sub(p.first,p.last)
   else out[#out+1]={time=w.time,first=first,last=last,text=w.text,suppliedEnd=w.endTime} end
  end
 end
 if #out==0 then return nil end
 if not whitespace(row.text:sub(out[#out].last+1)) then return nil end
 if explicitEnd and explicitEnd<out[#out].time then return nil end
 for i,w in ipairs(out) do
  if w.suppliedEnd then
   if out[i+1] and w.suppliedEnd>out[i+1].time+0.0001 then return nil end
   w.finish=w.suppliedEnd
  elseif out[i+1] then w.finish=out[i+1].time
  elseif explicitEnd then w.finish=explicitEnd
  else
   -- There is no supplied last-word end time. Illuminate it at its real start
   -- with a short cosmetic fade, rather than invent a long held-vocal duration.
   w.finish=w.time+math.min(0.16,math.max(0,(boundary or w.time+0.16)-w.time))
   w.endInferred=true
  end
 end
 return out
end

-- Mutates timing annotations only. The caller's row text and time stay unchanged.
-- Next *distinct* line is used, so simultaneous lines do not divide by zero.
function K.Prepare(rows,duration)
 if type(rows)~='table' then return {} end
 if not finite(duration) or duration<=0 or duration>86400 then duration=nil end
 local boundary=duration
 for i=math.min(#rows,MAX_ROWS),1,-1 do
  local row=rows[i]
  if type(row)=='table' and finite(row.time) and type(row.text)=='string' then
   if rows[i+1] and finite(rows[i+1].time) and rows[i+1].time>row.time then
    boundary=rows[i+1].time
   end
   local limit=boundary and boundary>row.time and boundary or nil
   row.karaokeExact=nil;row.karaokeEstimated=nil;row.karaokeKind='line'
   local chars=#row.text<=MAX_LINE and decode(row.text)
   if chars and vocal(chars) then
    row.karaokeExact=exact(row,limit)
    local parts=tokens(row.text,chars)
    if parts and #parts>0 then
     local weight=0
     for _,p in ipairs(parts) do weight=weight+p.weight end
     local span=clamp(weight*0.50,1.2,14)
     if limit then span=math.min(span,limit-row.time) end
     -- When a known track end is already behind the row, show its text only.
     if not limit and duration and row.time>=duration then span=0 end
     if span>0.02 then
      local at=row.time
      for _,p in ipairs(parts) do
       p.time=at;p.finish=at+span*p.weight/weight;at=p.finish
      end
      row.karaokeEstimated=parts
     end
    end
    row.karaokeKind=row.karaokeExact and 'word' or row.karaokeEstimated and 'estimated' or 'line'
   end
  end
 end
 return rows
end

function K.Frame(row,position,mode)
 local result={prefix='',active='',progress=0,timing='line',index=0}
 if type(row)~='table' or not finite(position) or mode==0 then return result end
 local cues=row.karaokeExact
 if cues then result.timing='word'
 elseif mode~=1 then cues=row.karaokeEstimated;if cues then result.timing='estimated' end end
 if type(cues)~='table' or #cues==0 then return result end
 local lo,hi,index=1,#cues,0
 while lo<=hi do
  local mid=math.floor((lo+hi)/2)
  if cues[mid].time<=position then index=mid;lo=mid+1 else hi=mid-1 end
 end
 if index==0 then return result end
 local cue=cues[index];result.index=index
 if position>=cue.finish then
  result.prefix=index==#cues and row.text or row.text:sub(1,cue.last)
  result.progress=1
 else
  result.prefix=row.text:sub(1,cue.first-1);result.active=cue.text
  result.progress=clamp((position-cue.time)/math.max(0.000001,cue.finish-cue.time),0,1)
 end
 return result
end

-- Classification only: never rewrite the source or the displayed substring.
-- Count non-combining Unicode scalars as a conservative width approximation;
-- e.g. a supplementary emoji counts once, not as four UTF-8 bytes. Whitespace
-- at either end is ignored, but any internal Unicode space marks a phrase.
function K.SingleToken(text)
 local chars=type(text)=='string' and #text<=MAX_LINE and decode(text)
 if not chars then return false,0 end
 local groups,glyphs,inToken=0,0,false
 for _,c in ipairs(chars) do
  if space(c.cp) or c.cp==8203 then
   inToken=false
  else
   if not inToken then groups=groups+1;inToken=true end
   if not combining(c.cp) then glyphs=glyphs+1 end
  end
 end
 return groups==1,glyphs
end

-- Rainmeter's native inline matcher uses PCRE16 with the UTF16 flag. Escape
-- full Unicode scalar values as hexadecimal, avoiding variable/section expansion as well
-- as regex metacharacters. Prefix anchoring selects a repeated word just once.
local function hex(text)
 local chars=type(text)=='string' and #text<=MAX_LINE and decode(text)
 if not chars then return nil end
 local parts={}
 for _,c in ipairs(chars) do
  local cp=c.cp
  parts[#parts+1]=string.format('\\x{%04X}',cp)
 end
 return table.concat(parts)
end
function K.Pattern(prefix,active)
 local p,a=hex(prefix),hex(active)
 if not p or not a then return '(?!)','(?!)' end
 return p~='' and '\\A('..p..')' or '(?!)',
        a~='' and '\\A'..p..'('..a..')' or '(?!)'
end

return K
