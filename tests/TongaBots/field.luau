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
    loadModule("Steering").DoorStep,loadModule("Steering").Face = noop,noop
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
    b.ApplyInput,b.ApplyPose,b.ApplySeparation,b.NoteIdle,b.UpdateFall=noop,noop,noop,noop,noop
    b.lifeTime,b.vehicleRoll,b.meleeOnly,b.rulesMelee=0,1,false,true
    b.player.id,b.player.teamId = 9,42
    target.player,target.position={name="target"},vector.create(30,0,0)
    local function resetRound()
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
            actor.Update(b,1/30,soldier,others or {},false)
            if b.action.fire or b.action.melee then shots+=1 end
            if b.action.interact then inputs+=1 end
            if b.lastBranch=="combat hold" then holds+=1 end
        end
        return holds
    end
    resetRound()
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
    transform.trans=door
    run(40)
    assert(last.x==10 and last.y==0 and inputs==0)
    transform.trans=vector.create(9,0,0)
    loadModule("Perception").IsSightBlocked = yes
    run(12)
    assert(inputs==0,"interact through wall")
    loadModule("Perception").IsSightBlocked = no
    run(18)
    assert(inputs>0 and resources.Metrics().confirmed==0 and not b.dakar.armed)
    local gun={GetShootSpace=noop,primaryAmmo=20,secondaryAmmo=30,weaponState=5,data={Is=no,Name="Rifle"}}
    local list={[1]=gun}
    local wc={weapons=list,currentWeapon=gun,currentWeaponSlot=0}
    soldier.weaponsComponent=wc
    run(14)
    assert(b.dakar.armed and resources.Metrics().confirmed==1 and not b.action.interact)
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
