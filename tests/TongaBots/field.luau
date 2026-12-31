-- Run the real Bot -> Combat -> Firing chain, with controlled sightings
-- and a counter in place of engine path/physics and weapon responses.
do
    local actor,round,field = loadModule("Bot"),loadModule("FirestormRound"),loadModule("FirestormField")
    local resources = loadModule("FirestormResources")
    loadModule("Weapon").Live,loadModule("Firing").Update = realLive,realFire
    host.Game.GetGameMode = function() return "DakarSquad0" end
    host.PlayerManager.GetPlayers = function() return {} end
    local shrinking = true
    host.PlayerManager.ReadFirestorm = function()
        return shrinking and 3 or 2,1,100,1,0,0,10000,shrinking and 8500 or 0,0,7500,0,0,0,0,0,0,0,0
    end
    host.NavMesh.IsAvailable = yes
    host.RaycastManager.RaycastHits = no
    loadModule("Perception").IsSightBlocked = no
    aiming.OnTarget = yes
    melee.ApplyInputLock,melee.Busy,melee.TryAttack = noop,no,no
    loadModule("Bounds").IsOutsideOnFoot,loadModule("Bounds").Update = no,noop
    local steeringHost=boot({Steering=false,LocalNav={},Windows={}})
    loadModule("Steering").DoorStep,loadModule("Steering").Face = noop,steeringHost("Steering").Face
    loadModule("Water").Sample = noop
    loadModule("Perf").Start,loadModule("Perf").Stop = noop,noop
    local moves,last,shots,inputs = 0,nil,0,0
    loadModule("Navigator").Reset = noop
    loadModule("Navigator").NavigateTo = function(b,tf,point)
        moves += 1
        last = point
        b.move.forward = 1
    end
    local b = bot()
    b.grenades.timer=0
    host.EntryInputActionEnum=setmetatable({}, {__index=function(_,key) return key end})
    host.EntryInputFlags={AuthoritativeAiming=1}
    local presses,releases,down,onPress=0,0,false,nil
    b.input={SetLevel=function(_,key,value)
        if key~="EIAInteract" then return end
        if value==1 then
            assert(not down)
            presses+=1
            if onPress then onPress() end
        elseif down then releases+=1 end
        down=value==1
    end}
    b.ApplyInput,b.SetLevel=actor.ApplyInput,actor.SetLevel
    b.ApplyPose,b.ApplySeparation,b.NoteIdle,b.UpdateFall=noop,noop,noop,noop
    b.lifeTime,b.vehicleRoll,b.meleeOnly,b.rulesMelee=0,1,false,true
    b.player.id,b.player.teamId = 9,42
    target.player,target.position={name="target"},vector.create(30,0,0)
    local function resetRound()
        b.steer.viewYawKnown=false
        round.Reset({b},noop)
        round.Warmup(true,{b},clock.now)
        round.Warmup(false,{b},clock.now)
        b.dakar.state="Alive"
        b.combat.attackerTimer,b.combat.lastSeenTimer = 0,0
        clock.now+=1.1
    end
    local function run(n,others)
        moves,last,shots,inputs=0,nil,0,0
        local holds=0
        for _=1,n do
            clock.now+=1/30
            round.Update(clock.now,{b},{},0)
            -- This fixture starts directly on foot and skips the landing event.
            resources.Update(clock.now,0)
            actor.Update(b,1/30,soldier,others or {},false)
            if b.action.fire or b.action.melee then shots+=1 end
            if b.action.interact then inputs+=1 end
            if b.lastBranch=="combat hold" then holds+=1 end
        end
        return holds
    end
    resetRound()
    local recoverBefore=resources.Metrics().recover
    b.dakar.still,b.dakar.idleAt,b.dakar.recovery=transform.trans,clock.now-20,0
    field.Progress(b,transform.trans,clock.now,"order","Firestorm resource")
    assert(resources.Metrics().recover==recoverBefore and not b.dakar.still,
        "resource-route recovery must be owned by Round.Search")
    seen = true
    assert(run(240)==0 and moves==240 and shots==0)
    shrinking=false
    clock.now+=1.1
    assert(run(240)==0 and moves>230 and shots==0 and not b.dakar.armed)
    print("PASS empty hands after circle transition, 30 m visible enemy, navigation ticks",moves,"of 240")
    target.position=vector.create(10,0,0)
    assert(run(12)==0 and last.x<0 and shots==0)
    seen=false
    assert(run(240)==0 and moves>230 and shots==0 and resources.Metrics().recover>0)
    print("PASS retreat without a gun, resume search, displacement-based recovery")
    resetRound()
    local door = vector.create(6,0,0)
    loadModule("Doors").NearestInfo=function() return {position=door,x=6,z=0,fx=1,fz=0} end
    local goods = {}
    local function item(kind,x,y)
        table.insert(goods,{transform={trans=vector.create(x,y,0)},data={
            Is=no,LootType=kind}})
    end
    item(0,10,0)
    goods[1].data.InteractionData={DistanceToInteract=2.0,MaxLookAtAngle=0.9,InteractionDuration=0.7}
    item("LootPickupType_Weapon",11,0)
    item(4,9,4)
    item(3,10,1)
    item(2,10,1.1)
    host.EntityManager = {GetIterator=function(_,kind)
        local i = 0
        return {Next=function()
            i += 1
            if kind=="ServerLootItemEntity" then return goods[i] end
        end}
    end}
    for i=1,6 do resources.Update(clock.now-1.8+i*0.2,0) end
    run(20)
    assert(last==door and b.dakar.item.kind=="weapon" and not b.action.interact)
    assert(b.dakar.item.distanceToInteract==2.0 and b.dakar.item.maxLookAtAngle==0.9
        and b.dakar.item.hold==0.7)
    transform.trans=door
    run(40)
    assert(last.x==10 and last.y==0 and inputs==0)
    transform.trans=vector.create(8.4,0,0)
    run(10)
    assert(b.move.forward>0 and presses==0,"stopped short of loot")
    transform.forward=vector.create(-1,0,0)
    transform.trans=vector.create(9,0,0)
    run(12)
    assert(presses==0,"interact while facing away")
    transform.forward=vector.create(1,0,0)
    b.steer.viewYawKnown=false
    loadModule("Perception").IsSightBlocked = yes
    run(12)
    assert(presses==0,"interact through wall")
    loadModule("Perception").IsSightBlocked = no
    run(18)
    assert(inputs>0 and down and presses==1 and resources.Metrics().presses==1)
    assert(b.input.authoritativeAimingPitch< -0.7 and resources.Metrics().confirmed==0 and not b.dakar.armed)
    local gun={GetShootSpace=noop,primaryAmmo=20,secondaryAmmo=30,weaponState=5,data={Is=no,Name="Rifle"}}
    local list={[1]=gun}
    local wc={weapons=list,currentWeapon=gun,currentWeaponSlot=0}
    soldier.weaponsComponent=wc
    run(14)
    assert(b.dakar.armed and resources.Metrics().confirmed==1 and not down and releases==1)
    assert(not b.dakar.item or b.dakar.item.kind~="weapon")
    print("PASS same-floor door then loot, interaction only in reach, observed slot gain and duplicate suppression")
    seen=true
    target.position=vector.create(19,0,0)
    run(120)
    assert(shots>0,"no gunfire with real ammunition")
    gun.primaryAmmo,gun.secondaryAmmo=0,0
    assert(run(30)==0 and shots==0 and last.x<transform.trans.x)
    print("PASS live rifle, real trigger logic, no attack after final round")
    seen=false
    local function untilTrue(check,n)
        for _=1,n do
            run(1)
            if check() then return end
        end
        error("timeout at "..tostring(b.lastBranch))
    end
    local function beginPickup()
        table.clear(goods)
        table.clear(list)
        wc.currentWeapon=nil
        transform.trans=vector.create(7.5,0,0)
        presses,releases,onPress=0,0,nil
        assert(not down)
        resetRound()
        item(0,10,0)
        goods[1].data.OverrideInteractionDuration=0.85
        for i=1,6 do resources.Update(clock.now-1.8+i*0.2,0) end
        run(15)
        assert(not down and b.move.forward>0)
        transform.trans=vector.create(9,0,0)
        untilTrue(function() return down end,12)
        assert(presses==1 and resources.Metrics().gunTries==1)
    end
    beginPickup()
    run(26)
    assert(down and releases==0,"interact released before configured duration")
    untilTrue(function() return b.move.forward<0 end,32)
    assert(not down and releases==1 and resources.Metrics().timeouts==1)
    transform.trans=vector.create(7.9,0,0)
    run(4)
    assert(b.move.forward>0 and not down)
    transform.trans=vector.create(9,0,0)
    run(10)
    assert(b.move.forward>0 and presses==1)
    transform.trans=vector.create(9.5,0,0)
    run(115)
    local m=resources.Metrics()
    assert(not down and presses==2 and releases==2 and m.presses==2 and m.retries==1)
    assert(m.timeouts==2 and m.confirmed==0 and not b.dakar.item)
    beginPickup()
    run(125)
    assert(presses==1 and not down and not b.dakar.item,"retried in place")
    beginPickup()
    shrinking=true
    clock.now+=1.1
    run(2)
    assert(not down and not b.dakar.pending and not b.dakar.item and b.dakar.rotating)
    shrinking=false
    print("PASS held input, explicit release, one closer retry, blocked retreat and urgent circle cancellation")
    -- Feed yaw and throttle back into a simple flat-ground motion model.
    -- No teleporting between the two attempts in this case.
    resetRound()
    transform.trans,transform.forward=vector.create(7.2,0,0),vector.create(0,0,1)
    presses,releases=0,0
    local distanceAtPress={}
    onPress=function() table.insert(distanceAtPress,10-transform.trans.x) end
    for _=1,270 do
        run(1)
        if releases==2 then break end
        if b.dakar.precise then
            local yaw=b.input.authoritativeAimingYaw
            transform.forward=vector.create(-math.sin(yaw),0,math.cos(yaw))
            transform.trans+=transform.forward*(b.move.forward*3.5/30)
        end
    end
    assert(presses==2 and releases==2 and resources.Metrics().retries==1)
    assert(distanceAtPress[1]>1.0 and distanceAtPress[1]<=1.15)
    assert(distanceAtPress[2]>0.75 and distanceAtPress[2]<=0.9)
    transform.forward=vector.create(1,0,0)
    print("PASS commanded yaw and throttle, continuous 30 Hz approach, backtrack and re-entry")
    beginPickup()
    host.SoldierWeaponData=function(d) return d end
    local bullet={Is=function(_,name) return name=="BulletEntityData" end}
    local rifle={Name="Rifle",Is=function(_,name) return name=="SoldierWeaponData" end,
        WeaponFiring={PrimaryFire={Shot={ProjectileData=bullet}}}}
    local empty={primaryAmmo=0,secondaryAmmo=0,data=rifle,GetShootSpace=noop,weaponState=5}
    -- Delayed host response to the second input. The loot vanishes before
    -- the weapon component changes. A zero-round gun must not enable fire.
    untilTrue(function() return b.move.forward<0 end,55)
    transform.trans=vector.create(7.9,0,0)
    run(2)
    onPress=function()
        assert(presses==2 and b.dakar.item.kind=="weapon")
        b.dakar.item.expires=0
        table.clear(goods)
    end
    transform.trans=vector.create(9.5,0,0)
    untilTrue(function() return down end,15)
    run(2)
    assert(not down and not b.dakar.item and b.dakar.pending)
    list[1],wc.currentWeapon=empty,empty
    run(16)
    m=resources.Metrics()
    assert(m.gunGains==1 and m.ammoGains==0 and m.confirmed==1)
    assert(b.dakar.inv.firearms==1 and not b.dakar.armed and shots==0)
    item(0,10.2,0)
    item(4,10.5,0)
    onPress=function()
        assert(b.dakar.item.kind=="ammo")
        empty.primaryAmmo=12
    end
    untilTrue(function() return m.ammoGains>0 end,210)
    run(40)
    assert(b.dakar.armed and not down and presses==3 and m.confirmed==2 and m.ammoTries==1)
    assert(not b.dakar.item and not b.dakar.pending and m.gunTries==2)
    print("PASS delayed empty firearm, no attack, prefer ammunition, gain on input, no duplicate pickup")
    onPress=nil
    list[1],wc.currentWeapon=gun,gun
    host.EntityManager=nil
    resetRound()
    soldier.health=50
    run(5)
    assert(b.action.medPouch and not b.action.fire)
    soldier.health=100
    run(3)
    list[5]={primaryAmmo=1,data={Is=no,Name="Items/ArmorPlate"}}
    run(20)
    assert(b.action.selectWeapon==5)
    wc.currentWeaponSlot,wc.currentWeapon=4,list[5]
    run(2)
    assert(b.action.fire and not b.dakar.armed)
    list[5].primaryAmmo=0
    run(2)
    assert(not b.action.fire)
    run(35,{{id=1,team=42,position=vector.create(69,0,0)},{id=2,team=2,position=vector.create(-90,0,0)}})
    assert(last.x==69)
    print("PASS treatment inputs, plate slot use, same-team regroup")
    -- Load the actual throwable controller separately from the generic
    -- combat tests' controlled throw timing.
    local get,env = boot({Grenades=false})
    env.SoldierWeaponData = function(d) return d end
    env.Game.GetGameMode = host.Game.GetGameMode
    host.SoldierWeaponData = env.SoldierWeaponData
    local throw = get("Grenades")
    b.grenades = throw.NewState()
    local grenade = {Name="Grenade_AntiTank",WeaponFiring={PrimaryFire={Shot={}}}}
    function grenade:Is(name) return name=="SoldierWeaponData" end
    list[7] = {primaryAmmo=1,data=grenade}
    gun.primaryAmmo=10
    wc.currentWeaponSlot,wc.currentWeapon=0,gun
    clock.now+=1
    field.Prepare(b,soldier,clock.now)
    assert(b.dakar.armed and b.dakar.inv.throwable==1)
    assert(throw.TryAntiTank(b,soldier,transform.trans+vector.create(15,0,0),"test"))
    assert(throw.Update(b,soldier,{feet=transform.trans,fwdX=1,fwdZ=0},0.05) and b.action.throwGrenade)
    print("PASS acquired anti-tank grenade identified and throw input requested")
end
