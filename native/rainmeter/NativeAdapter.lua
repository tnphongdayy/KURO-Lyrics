-- KURO 4.0 Native adapter: Spotify Desktop via Windows Media Session.
-- UTF-8 without BOM. Never reads Spicetify token or its current.json.
local Native={}
local function valid(s,max)
 return type(s)=='string' and #s<=(max or 2048) and not s:find('[%z\r\n]')
end
local function finite(n) return type(n)=='number' and n==n and n~=math.huge and n~=-math.huge end
local function read(path)
 local f=io.open(path,'rb');if not f then return nil end
 local s=f:read(2097153);f:close()
 return s and #s<=2097152 and s or nil
end
function Native.New(profile)
 local self={snapshot=nil,cycle=0,lastKey='',changed=false}
 local basedir=os.getenv('LOCALAPPDATA')
 if not basedir or basedir=='' or not profile or type(profile.DecodeJson)~='function' then return nil end
 local path=basedir..'\\KURO-Lyrics\\native-current.json'
 function self:Update()
  self.cycle=self.cycle+1
  if self.cycle%5~=1 then return end
  local source=read(path)
  if not source then self.snapshot=nil;return end
  local ok,obj=pcall(profile.DecodeJson,source)
  if not ok or type(obj)~='table' or obj.provider~='windows-media-session' then self.snapshot=nil;return end
  if not valid(obj.sourceAppId) or not obj.sourceAppId:lower():find('spotify',1,true) then self.snapshot=nil;return end
  if not finite(obj.epoch) or math.abs(os.time()-obj.epoch)>5 then self.snapshot=nil;return end
  if not valid(obj.title) or not valid(obj.artist) or not valid(obj.album) or
     not finite(obj.positionMs) or not finite(obj.durationMs) or
     (obj.state~=0 and obj.state~=1 and obj.state~=2) then self.snapshot=nil;return end
  if obj.positionMs<0 or obj.durationMs<0 or obj.durationMs>86400000 then self.snapshot=nil;return end
  if type(obj.lines)~='table' or #obj.lines>3000 then obj.lines={} end
  self.snapshot=obj
 end
 function self:String(name)
  local s=self.snapshot or {}
  local map={Title='title',Artist='artist',Album='album',Cover='cover'}
  if map[name] then return valid(s[map[name]],4096) and s[map[name]] or '' end
  if name=='Player' then return self.snapshot and 'Spotify Native' or '' end
  if name=='CoverAddress' then return '' end
  return ''
 end
 function self:Value(name)
  local s=self.snapshot or {}
  if name=='State' then return s.state or 0 end
  if name=='Position' then return (s.positionMs or 0)/1000 end
  if name=='Duration' then return (s.durationMs or 0)/1000 end
  return 0
 end
 function self:RefreshLyrics()
  if not self.snapshot or not valid(self.snapshot.title) then return false end
  local commandPath=basedir..'\\KURO-Lyrics\\native-command.txt'
  local f=io.open(commandPath,'wb')
  if not f then return false end
  local ok=pcall(function() f:write('RefreshLyrics') end)
  f:close()
  return ok
 end
 function self:Snapshot() return self.snapshot end
 return self
end
return Native
