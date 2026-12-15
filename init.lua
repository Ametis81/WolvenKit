-- Manual test only. Never target the real player or replace a held item.
local target, overlay, timer
local history = {}
local function log(line)
    print("[Kerry B] " .. line)
    table.insert(history, line)
    if #history > 10 then table.remove(history, 1) end
end

local function safe(fn, ...)
    local ok, err = pcall(fn, ...)
    if not ok then log("Error: " .. tostring(err)) end
end

local function isCopy(p)
    return p and p:GetRecordID() == TweakDBID.new("Character.Player_Puppet_Photomode")
        and p:GetEntityID().hash ~= Game.GetPlayer():GetEntityID().hash
end

local function test(attach)
    if not target or not Game.GetPhotoModeSystem():IsPhotoModeActive() then
        return log("No V copy. Re-enter Photo Mode on foot.")
    end
    local p = Game.FindEntityByID(target)
    if not isCopy(p) then return log("V copy unavailable. No changes.") end
    local ts = Game.GetTransactionSystem()
    local slot = TweakDBID.new("AttachmentSlots.WeaponRight")
    local guitar = TweakDBID.new("Items.sq017_electric_guitar_kerry")
    if not TweakDB:GetRecord(guitar) then return log("Missing Kerry guitar record") end
    local data = ts:GetItemDataByTDBID(p, guitar)
    local held = ts:GetItemInSlot(p, slot)
    local state = "empty"
    if held then
        state = held:GetItemID().id == guitar and "Kerry guitar" or "other item"
    elseif not ts:IsSlotEmpty(p, slot) then
        state = "busy"
    end
    log("Inventory: " .. (data and "Kerry guitar" or "no guitar") .. " | Right: " .. state)
    if not attach or state ~= "empty" or timer then return end
    if not data then
        local ok = ts:GiveItem(p, ItemID.FromTDBID(guitar), 1)
        log("GiveItem: " .. tostring(ok))
        if not ok then return end
        data = ts:GetItemDataByTDBID(p, guitar)
        if not data then return log("Item pending. Check again before retrying.") end
    end
    local item = data:GetID()
    if not ts:IsSlotEmpty(p, slot) then return log("Slot changed. Stopped.") end
    if not ts:CanPlaceItemInSlot(p, slot, item) then return log("CanPlaceItemInSlot: false") end
    local added = ts:AddItemToSlot(p, slot, item, true)
    log("AddItemToSlot: " .. tostring(added))
    if added then timer = 2 end
end

registerForEvent("onInit", function()
    ObserveAfter("PhotoModePlayerEntityComponent", "SetupInventory", function(c)
        safe(function()
            if isCopy(c.fakePuppet) then
                target, timer = c.fakePuppet:GetEntityID(), nil
                history = {}
                log("V photo copy ready")
            end
        end)
    end)
    Observe("gameuiPhotoModeMenuController", "OnHide", function()
        target, timer = nil, nil
    end)
end)
registerForEvent("onUpdate", function(dt)
    if not timer then return end
    timer = timer - dt
    if timer <= 0 then
        timer = nil
        log("After 2 seconds")
        safe(test, false)
    end
end)
registerForEvent("onOverlayOpen", function() overlay = true end)
registerForEvent("onOverlayClose", function() overlay = false end)
registerForEvent("onDraw", function()
    if not overlay then return end
    if ImGui.Begin("Kerry Guitar Test B") then
        if ImGui.Button("Check") then safe(test, false) end
        ImGui.SameLine()
        if ImGui.Button("Attach to V copy") then safe(test, true) end
        for _, line in ipairs(history) do ImGui.TextWrapped(line) end
    end
    ImGui.End()
end)
