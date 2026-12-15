-- Manual probe. No TweakDB writes. Use the original Hound pack with
-- POSE_GUITAR on Kerry_Guitar1 only. Test with V alone, on foot.
local pose = "PhotoModePoses.hound_basegame_pack_kerry_guitar1_male"
local guitar = "Items.sq017_electric_guitar_kerry"
local johnny = "Items.int_accessories_001__johnnysguitar"
local slot = "AttachmentSlots.WeaponRight"
local menu, key, target, timer, overlay
local lines = {}
local function log(s)
    print("[Kerry C2] " .. s)
    table.insert(lines, s)
    if #lines > 13 then table.remove(lines, 1) end
end
local function safe(fn, ...)
    local ok, err = pcall(fn, ...)
    if not ok then log("Error: " .. tostring(err)) end
end
local function reset()
    menu, key, target, timer = nil, nil, nil, nil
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
        if v.optionText == "Kerry_Guitar1" then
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
local function check(swap)
    if not target or not Game.GetPhotoModeSystem():IsPhotoModeActive() then
        return log("No V copy. Re-enter Photo Mode on foot.")
    end
    local p = Game.FindEntityByID(target)
    if not copy(p) then return log("V copy unavailable") end
    local ts, hand, k = Game.GetTransactionSystem(), TweakDBID.new(slot), TweakDBID.new(guitar)
    local held = ts:GetItemInSlot(p, hand)
    local old = held and held:GetItemID()
    local path = old and name(old.id) or "empty"
    log("Right: " .. path)
    local cfg = TweakDB:GetFlat(pose .. ".acceptedWeaponConfig")
    local config = cfg and cfg.value or "missing"
    log("Guitar1 config: " .. tostring(config))
    local current = selected()
    log("Selected: " .. current .. " | Selector: " .. tostring(key))
    if not swap or timer then return end
    if current ~= "Kerry_Guitar1" or config ~= "POSE_GUITAR" or key ~= 6 then
        return log("Stopped: need V + Kerry_Guitar1 + POSE_GUITAR")
    end
    log("Expected: " .. johnny)
    if old then
        log("Raw ID equal: " .. tostring(old.id == TweakDBID.new(johnny))
            .. " | Name equal: " .. tostring(path == johnny) .. " | Length: " .. #path)
    end
    if not old or not isJohnny(old.id, path) then
        return log("Stopped: expected Johnny guitar in right hand")
    end
    if not TweakDB:GetRecord(k) then return log("Missing Kerry item") end
    local data = ts:GetItemDataByTDBID(p, k)
    if not data then
        if not ts:GiveItem(p, ItemID.FromTDBID(k), 1) then return log("GiveItem failed") end
        data = ts:GetItemDataByTDBID(p, k)
    end
    if not data then return log("Item not ready") end
    local item = data:GetID()
    local now = ts:GetItemInSlot(p, hand)
    local live = now and now:GetItemID()
    if not live or name(live.id) ~= path or not isJohnny(live.id, path)
        or selected() ~= current or not copy(p) then return log("Selection changed") end
    log("Swapping Johnny -> Kerry")
    if not ts:RemoveItemFromSlot(p, hand) then return log("Could not detach original") end
    local ok, added = pcall(function()
        return ts:IsSlotEmpty(p, hand) and ts:CanPlaceItemInSlot(p, hand, item)
            and ts:AddItemToSlot(p, hand, item, true)
    end)
    if not ok or not added then
        log("Attach failed: " .. tostring(added))
        if ts:IsSlotEmpty(p, hand) then log("Restore: " .. tostring(ts:AddItemToSlot(p, hand, live, true))) end
    else
        log("Kerry attach accepted")
    end
    timer = 2
end
registerForEvent("onInit", function()
    ObserveAfter("PhotoModePlayerEntityComponent", "SetupInventory", function(c)
        safe(function()
            if copy(c.fakePuppet) then
                target, timer = c.fakePuppet:GetEntityID(), nil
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
    if not timer then return end
    timer = timer - dt
    if timer <= 0 then
        timer = nil
        log("After 2 seconds")
        safe(check, false)
    end
end)
registerForEvent("onOverlayOpen", function() overlay = true end)
registerForEvent("onOverlayClose", function() overlay = false end)
registerForEvent("onDraw", function()
    if not overlay then return end
    if ImGui.Begin("Kerry Guitar Test C2") then
        if ImGui.Button("Check") then safe(check, false) end
        ImGui.SameLine()
        if ImGui.Button("Swap once") then safe(check, true) end
        for _, s in ipairs(lines) do ImGui.TextWrapped(s) end
    end
    ImGui.End()
end)
