namespace Source1.Portals.Prefabs;

[Library]
public static class Weapons
{
	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> PortalGun() =>
		EntityPrefab.WeaponSet<PortalGun>( "portal", WeaponBucket.Melee, "portalgun", "Portal Gun", "models/weapons/w_portalgun.mdl", "models/weapons/v_portalgun.mdl", w =>
		{
			w.DisplayName = "Portal Gun";
			w.Ballistics = w.Ballistics with { Damage = 0, Force = 0 };
			w.ClipMaxSize = 1;
			w.DeployTime = 0.5f;
			w.HoldType = "tool";
			// Fire either portal every half second.
			w.PrimaryDelay = 0.5f;
			w.SecondaryDelay = 0.5f;
			w.StartingAmmo = 0;
			w.UsableByNpcs = false;
			w.UsesAmmo = false;
		}, v =>
		{
			// The rig has arm bones, but the gun is drawn on its own. Fitting
			// Sandbox arms to those bones exposes a shoulder during turns.
			v.ReplaceHands = false;
			v.Idle = "idle";
			v.Draw = "draw";
			v.Fire = "fire1";
			v.SecondaryFire = "fire1";
			v.DryFire = null;
			v.Reload = null;
			v.EjectBrass = null;
		} );
}
