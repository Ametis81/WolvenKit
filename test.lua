local events,obs={},{}
function registerForEvent(k,v) events[k]=v end
function ObserveAfter(c,k,v) obs[k]=v end
Observe=ObserveAfter
local clicked,gives,adds,held,data,can,active,hash,record=nil,0,0,nil,nil,true,true,2,"Character.Player_Puppet_Photomode"
local function yes() return true end
local function noop() end
local function same(v) return v end
ImGui={Begin=yes,End=noop,SameLine=noop,TextWrapped=noop,Button=function(s)return clicked==s end}
TweakDBID={new=same}
ItemID={FromTDBID=same}
TweakDB={GetRecord=yes}
local p={GetRecordID=function() return record end,GetEntityID=function()return {hash=hash}end}
local ts={GetItemDataByTDBID=function()return data end, GetItemInSlot=function()return held end, IsSlotEmpty=function()return not held end,
GiveItem=function(_,obj,id) assert(obj==p) gives=gives+1 data={GetID=function() return id end} return true end,
CanPlaceItemInSlot=function()return can end,
AddItemToSlot=function(_,obj,slot,id) assert(obj==p and slot=="AttachmentSlots.WeaponRight" and id=="Items.sq017_electric_guitar_kerry") adds=adds+1 held={GetItemID=function()return {id={value=id}}end} return true end}
Game={GetPlayer=function()return {GetEntityID=function()return {hash=1}end}end,FindEntityByID=function()return p end, GetTransactionSystem=function()return ts end,GetPhotoModeSystem=function()return {IsPhotoModeActive=function()return active end}end}
local cfg="POSE_GUITAR"
TweakDB.GetFlat=function() return {value=cfg} end
local function hold(id) held={GetItemID=function()return {id={value=id}}end} end
local removes=0
ts.RemoveItemFromSlot=function() removes=removes+1 held=nil return true end
ts.AddItemToSlot=function(_,obj,slot,id) assert(obj==p and slot=="AttachmentSlots.WeaponRight") adds=adds+1 hold(type(id)=="table" and id.id.value or id) return true end
local idx=0
local row={m_OptionSelectorValues={{optionText="Kerry_Guitar1"},{optionText="Kerry_Guitar2"}},GetSelectedOptionIndex=function()return idx end}
local menu={m_currentNpc=-1,GetMenuItem=function()return row end}
local j,k="Items.int_accessories_001__johnnysguitar","Items.sq017_electric_guitar_kerry"
local values=row.m_OptionSelectorValues
for i=1,8 do values[i]={optionText="Kerry_Guitar"..i} end
values[9]={optionText="Other"}
TweakDB.GetFlat=function(_,key)
assert(key=="PhotoModePoses.hound_basegame_pack_kerry_guitar"..(idx+1).."_male.acceptedWeaponConfig")
return {value=idx==0 and "POSE_GUITAR" or "POSE_HIDE_WEAPON"} end
dofile(arg[1])
events.onInit()
local function tick(n) for i=1,n or 10 do events.onUpdate(0.13) end end
local function right() return held and held:GetItemID().id.value end
obs.SetupInventory({fakePuppet=p})
obs.OnSetupOptionSelector(menu,6,values)
obs.OnSetupOptionSelector({},57,values)
tick() assert(not held)
hold(j) tick() assert(right()==k)
for i=1,7 do idx=i held=nil tick() assert(right()==k) end
assert(gives==1 and adds==8)
idx=8 tick() assert(not held)
idx=0 hold(j) tick() assert(right()==k and adds==9)
idx=1 hold("Items.Phone") tick() assert(right()=="Items.Phone")
idx=0 hold(j) can=false tick(30) assert(right()==j and adds==12)
can=true idx=1 held=nil tick(1) idx=8 tick() assert(not held)
idx=2 hash=1 tick() assert(not held)
hash=2 record="Character.NPC" tick() assert(not held)
record="Character.Player_Puppet_Photomode" tick() assert(right()==k)
obs.OnHide() held=nil tick() assert(not held)
print("PASS")
