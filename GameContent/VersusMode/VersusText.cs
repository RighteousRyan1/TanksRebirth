namespace TanksRebirth.GameContent.VersusMode;

/// <summary>The texts of the versus mode, in French or in English.</summary>
public static class VersusText {
    public static bool IsFrench => TankGame.GameLanguage?.ActiveLang.Language == "fr";
    public static string Tr(string french, string english) => IsFrench ? french : english;

    public static string ModeName(VersusModeKind mode) => mode switch {
        VersusModeKind.LastStanding => Tr("Dernier survivant", "Last One Standing"),
        VersusModeKind.Hunt => Tr("Chasse aux points", "Tank Hunt"),
        VersusModeKind.Hill => Tr("Roi de la colline", "King of the Hill"),
        VersusModeKind.Crown => Tr("La couronne", "The Crown"),
        _ => Tr("Arsenal", "Arsenal")
    };

    public static string ModeDescription(VersusModeKind mode) => mode switch {
        VersusModeKind.LastStanding => Tr("Des vies limitées : le dernier en jeu gagne la manche.", "Limited lives: the last one alive wins the round."),
        VersusModeKind.Hunt => Tr("+1 par char détruit, -1 si vous vous détruisez vous-même.", "+1 per tank destroyed, -1 if you destroy yourself."),
        VersusModeKind.Hill => Tr("Restez seul dans la zone pour marquer. Elle se déplace !", "Hold the zone alone to score. It moves around!"),
        VersusModeKind.Crown => Tr("Portez la couronne pour marquer. Tous les autres vous visent !", "Carry the crown to score. Everyone else is after you!"),
        _ => Tr("Chaque char détruit donne l'arme suivante. Finissez la série pour gagner !", "Every tank destroyed gives the next weapon. Finish the series to win!")
    };

    public static string WeaponName(VersusWeapon weapon) => weapon switch {
        VersusWeapon.Classic => Tr("Classique", "Classic"),
        VersusWeapon.Bouncer => Tr("Rebonds", "Bouncer"),
        VersusWeapon.Rocket => Tr("Roquettes", "Rockets"),
        VersusWeapon.Shotgun => Tr("Fusil à pompe", "Shotgun"),
        VersusWeapon.MachineGun => Tr("Mitraillette", "Machine Gun"),
        VersusWeapon.Explosive => Tr("Explosif", "Explosive"),
        VersusWeapon.Homing => Tr("Téléguidé", "Homing"),
        VersusWeapon.Mines => Tr("Mines", "Mines"),
        _ => Tr("Surprise", "Surprise")
    };

    public static string WeaponDescription(VersusWeapon weapon) => weapon switch {
        VersusWeapon.Classic => Tr("Les obus du jeu d'origine : 5 obus, 1 rebond.", "The shells of the original game: 5 shells, 1 bounce."),
        VersusWeapon.Bouncer => Tr("Des obus qui rebondissent 4 fois. Attention au retour !", "Shells that bounce 4 times. Mind your own!"),
        VersusWeapon.Rocket => Tr("Très rapides, sans rebond, 3 à la fois.", "Very fast, no bounce, 3 at a time."),
        VersusWeapon.Shotgun => Tr("3 obus par tir, avec du recul.", "3 shells per shot, with some recoil."),
        VersusWeapon.MachineGun => Tr("Gardez la gâchette enfoncée.", "Keep the trigger pulled."),
        VersusWeapon.Explosive => Tr("Tout explose à l'impact, même trop près de vous.", "Everything explodes on impact, even too close to you."),
        VersusWeapon.Homing => Tr("Des obus lents qui cherchent leur cible.", "Slow shells that look for their target."),
        VersusWeapon.Mines => Tr("Pas de canon, seulement 5 mines chacun.", "No cannon, only 5 mines each."),
        _ => Tr("Une arme au hasard à chaque réapparition.", "A random weapon every time you respawn.")
    };

    public static string BonusName(VersusBonus bonus) => bonus switch {
        VersusBonus.Speed => Tr("vitesse", "speed"),
        VersusBonus.Invisibility => Tr("invisible", "invisible"),
        VersusBonus.Homing => Tr("obus téléguidés", "homing shells"),
        _ => Tr("bouclier", "shield")
    };

    public static string TeamName(int team) => team switch {
        0 => Tr("Bleus", "Blue"),
        1 => Tr("Rouges", "Red"),
        2 => Tr("Verts", "Green"),
        _ => Tr("Jaunes", "Yellow")
    };
}
