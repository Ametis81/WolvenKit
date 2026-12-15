-- V only. Hound male pack, Kerry_Guitar1..8. No TweakDB writes.
local prefix = "PhotoModePoses.hound_basegame_pack_kerry_guitar"
local function number(label)
    return type(label) == "string" and label:match("^Kerry_Guitar([1-8])$")
end
local enabled, elapsed = true, 0
local last, attempts, cooldown, owned, pending
local function restart()
    last, attempts, cooldown, pending = nil, 0, 0, false
end
restart()
local guitar = "Items.sq017_electric_guitar_kerry"
local johnny = "Items.int_accessories_001__johnnysguitar"
local slot = "AttachmentSlots.WeaponRight"
local menu, key, target, overlay
local lines = {}
local function log(s)
    print("[Kerry C3] " .. s)
    table.insert(lines, s)
    if #lines > 13 then table.remove(lines, 1) end
end
local function safe(fn, ...)
    local ok, err = pcall(fn, ...)
    if not ok then log("Error: " .. tostring(err)) end
end
local function reset()
    menu, key, target, owned = nil, nil, nil, false
    restart()
end
local function copy(p)
    return p and p:GetRecordID() == TweakDBID.new("Character.Player_Puppet_Photomode")
        and p:GetEntityID().hash ~= Game.GetPlayer():GetEntityID().hash
end
local function name(id)
    local ok, value = pcall(function() return id.value end)
    if ok and type(value) == "string" and value ~= "" then return value end
    ok, value = pcall(function() return TDBID.ToStringDEBUG(id) end)
    if ok and type(value) == "string" and value ~= "" then return value end
    return tostring(id)
end
-- Match only the Johnny guitar record, allowing the single/double separator
-- in the item name. The CET display value can match even if raw IDs differ.
local function isJohnny(id, path)
    return path == johnny or path == "Items.int_accessories_001_johnnysguitar"
        or id == TweakDBID.new(johnny)
end
local function selector(ctrl, attr, options)
    -- Selector 6 observed for V. Do not let another list (57) overwrite it.
    if attr ~= 6 then return end
    if key == attr then key = nil end
    for _, v in ipairs(options) do
        if number(v.optionText) then
            menu, key = ctrl, attr
            log("Found pose selector " .. tostring(attr))
            return
        end
    end
end
local function selected()
    if not menu or not key then return "selector not found" end
    local row = menu:GetMenuItem(key)
    if not row then return "no menu row" end
    local i = row:GetSelectedOptionIndex()
    if i < 0 then return "no selection" end
    local values = row.m_OptionSelectorValues or row.OptionSelectorValues
    return values and values[i+1] and values[i+1].optionText or "no option text"
end
local function poll(inspect)
    if not target or not Game.GetPhotoModeSystem():IsPhotoModeActive() then return end
    local p = Game.FindEntityByID(target)
    if not copy(p) then return end
    local current = selected()
    local n = number(current)
    local ts, hand, k = Game.GetTransactionSystem(), TweakDBID.new(slot), TweakDBID.new(guitar)
    local held = ts:GetItemInSlot(p, hand)
    local old = held and held:GetItemID()
    local path = old and name(old.id) or "empty"
    if inspect then return log(current .. " | Right: " .. path) end
    if current ~= last then
        restart()
        last = current
        if n then log(current .. " | Right: " .. path) end
        return -- Wait one poll for Photo Mode to finish changing the pose.
    end
    if old and path ~= guitar then owned = false end
    if not enabled or not n then
        if owned and path == guitar and cooldown <= 0 then
            cooldown = 1
            owned = not ts:RemoveItemFromSlot(p, hand)
            log(owned and "Cleanup failed" or "Detached Kerry guitar")
        end
        return
    end
    if path == guitar or cooldown > 0 or attempts >= 3 then return end
    local cfg = TweakDB:GetFlat(prefix .. n .. "_male.acceptedWeaponConfig")
    local config = cfg and cfg.value
    -- C2 swap for stock guitars, B direct attachment for the original empty poses.
    if config == "POSE_GUITAR" then
        if not old or not isJohnny(old.id, path) then return end
    elseif config == "POSE_HIDE_WEAPON" then
        if old or not ts:IsSlotEmpty(p, hand) then return end
    else
        return
    end
    attempts, cooldown = attempts + 1, 0.6
    if not TweakDB:GetRecord(k) then return log("Missing Kerry item") end
    local data = ts:GetItemDataByTDBID(p, k)
    if not data and not pending then
        pending = ts:GiveItem(p, ItemID.FromTDBID(k), 1)
        data = ts:GetItemDataByTDBID(p, k)
    end
    if not data then return log("Item not ready") end
    pending = false
    local item = data:GetID()
    local now = ts:GetItemInSlot(p, hand)
    local live = now and now:GetItemID()
    if selected() ~= current or not copy(p) then return end
    if old then
        if not live or name(live.id) ~= path then return end
        if not ts:RemoveItemFromSlot(p, hand) then return log("Could not detach original") end
    elseif live then return end
    local ok, added = pcall(function()
        return ts:IsSlotEmpty(p, hand) and ts:CanPlaceItemInSlot(p, hand, item)
            and ts:AddItemToSlot(p, hand, item, true)
    end)
    if not ok or not added then
        log("Attach failed: " .. tostring(added))
        if live and ts:IsSlotEmpty(p, hand) then log("Restore: " .. tostring(ts:AddItemToSlot(p, hand, live, true))) end
    else
        owned = true
        log(current .. " | Kerry attached via " .. config)
    end
end
registerForEvent("onInit", function()
    ObserveAfter("PhotoModePlayerEntityComponent", "SetupInventory", function(c)
        safe(function()
            if copy(c.fakePuppet) then
                target, owned = c.fakePuppet:GetEntityID(), false
                restart()
                log("V copy ready")
            end
        end)
    end)
    Observe("gameuiPhotoModeMenuController", "OnHide", reset)
    ObserveAfter("gameuiPhotoModeMenuController", "OnSetupOptionSelector", function(ctrl, attr, values)
        safe(selector, ctrl, attr, values)
    end)
end)
registerForEvent("onUpdate", function(dt)
    if not target or (not enabled and not owned) or (not key and not owned) then return end
    elapsed = elapsed + dt
    if elapsed < 0.12 then return end
    cooldown, elapsed = cooldown - elapsed, 0
    local ok, err = pcall(poll, false)
    if not ok then
        log("Auto stopped: " .. tostring(err))
        reset()
    end
end)
registerForEvent("onOverlayOpen", function() overlay = true end)
registerForEvent("onOverlayClose", function() overlay = false end)
registerForEvent("onDraw", function()
    if not overlay then return end
    if ImGui.Begin("Kerry Guitar Test C3") then
        if ImGui.Button("Check") then safe(poll, true) end
        ImGui.SameLine()
        if ImGui.Button(enabled and "Pause auto" or "Resume auto") then
            enabled = not enabled
            restart()
        end
        for _, s in ipairs(lines) do ImGui.TextWrapped(s) end
    end
    ImGui.End()
end)
