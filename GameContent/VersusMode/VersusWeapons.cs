using System;
using System.Linq;
using TanksRebirth.GameContent.ID;
using TanksRebirth.GameContent.Tanks;

namespace TanksRebirth.GameContent.VersusMode;

public enum VersusWeapon {
    Classic,
    Bouncer,
    Rocket,
    Shotgun,
    MachineGun,
    Explosive,
    Homing,
    Mines,
    /// <summary>A random one at every spawn.</summary>
    Surprise
}

public static class VersusWeapons {
    /// <summary>The weapons of the Arsenal mode, in order.</summary>
    public static readonly VersusWeapon[] Ladder = [
        VersusWeapon.Classic, VersusWeapon.Bouncer, VersusWeapon.Shotgun, VersusWeapon.MachineGun,
        VersusWeapon.Homing, VersusWeapon.Rocket, VersusWeapon.Explosive
    ];

    /// <summary>Whether holding the trigger keeps shooting.</summary>
    public static bool IsAutomatic(VersusWeapon weapon) => weapon == VersusWeapon.MachineGun;

    /// <summary>Gives <paramref name="weapon"/> to <paramref name="tank"/>, also in the middle of a round. The speed of the tank belongs to the bonuses.</summary>
    public static void Equip(Tank tank, VersusWeapon weapon) {
        var p = tank.Properties;

        // the values of a normal player first, since the previous weapon changed some of them
        p.HasTurret = true;
        p.ShellType = ShellID.Player;
        p.ShellSpeed = 3f;
        p.ShellLimit = 5;
        p.RicochetCount = 1;
        p.ShellCooldown = 5;
        p.ShootStun = 5;
        p.ShellShootCount = 1;
        p.ShellSpread = 0f;
        p.Recoil = 0f;
        p.MineLimit = 2;
        p.ShellHoming = new();

        switch (weapon) {
            case VersusWeapon.Bouncer:
                p.RicochetCount = 4;
                p.ShellSpeed = 3.5f;
                break;
            case VersusWeapon.Rocket:
                p.ShellType = ShellID.Rocket;
                p.ShellSpeed = 6f;
                p.RicochetCount = 0;
                p.ShellLimit = 3;
                p.ShellCooldown = 20;
                break;
            case VersusWeapon.Shotgun:
                p.ShellShootCount = 3;
                p.ShellSpread = 0.17f;
                p.ShellLimit = 9;
                p.ShellCooldown = 35;
                p.Recoil = 2f;
                break;
            case VersusWeapon.MachineGun:
                p.ShellSpeed = 4f;
                p.RicochetCount = 0;
                p.ShellLimit = 10;
                p.ShellCooldown = 9;
                p.ShootStun = 0;
                break;
            case VersusWeapon.Explosive:
                p.ShellType = ShellID.Explosive;
                p.ShellSpeed = 3.5f;
                p.RicochetCount = 0;
                p.ShellLimit = 2;
                p.ShellCooldown = 40;
                break;
            case VersusWeapon.Homing:
                p.ShellType = ShellID.TrailedRocket;
                p.ShellSpeed = 3f;
                p.ShellLimit = 2;
                p.ShellCooldown = 30;
                SetHoming(tank);
                break;
            case VersusWeapon.Mines:
                p.HasTurret = false;
                p.ShellLimit = 0;
                p.MineLimit = 5;
                break;
        }

        // the array follows the limit only after a shot, and shells in flight must stay counted
        var shells = tank.OwnedShells.Where(s => s is not null).ToArray();
        Array.Resize(ref shells, Math.Max(shells.Length, p.ShellLimit));
        tank.OwnedShells = shells;
    }

    public static void SetHoming(Tank tank)
        => tank.Properties.ShellHoming = new() { Radius = 150f, Speed = tank.Properties.ShellSpeed, Power = 1f };
}
