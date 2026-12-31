using Sandbox;

namespace ShadowsOfTheEmpire;

// The Sandbox feed reads the host BaseNpc.DisplayName for both sides of a kill.
// Use actor identity rather than the names of the individual collision zones.
internal static class NpcFeed
{
	// Troops and probes eventually call FinishDeath, which posts this event.
	// The other PC actors retain or remove their own bodies and never call it.
	internal static void Report( MountedNpc npc, Component.IDamageable.DeathEvent death )
	{
		if ( npc is EchoCombat or ProbeDroid ) return;
		npc.Scene.RunEvent<Component.IDamageable.IEvents>( listener => listener.OnDied( death ) );
	}

	internal static string For( MountedNpc npc ) => npc switch
	{
		EchoCombat { Standalone: true } => npc.DisplayName,
		EchoCombat { Beast: true } => "Wampa",
		EchoCombat { Level: 4 or 5 } => "Snowtrooper",
		EchoCombat { CityRig: 5 } or EchoCombat { Level: 22, CityRig: 1 } => "Imperial Commando",
		EchoCombat { Level: 25 or 26 or 27 } actor => actor.DroidKind switch
		{
			3 => "Silver Palace Droid", 4 => "Assassin Droid", _ => "Coruscant Guard"
		},
		EchoCombat => "Stormtrooper",
		EchoZone or HothScout => "AT-ST",
		HothZone => "AT-AT",
		HothWing => "Snowspeeder",
		HothGun => "Rebel Turret",
		CityGun => "Turret",
		EchoTripod => "Echo Base Tripod Cannon",
		GallBoss boss => boss.Ship ? "Slave I" : "Boba Fett",
		GallPatrol => "Patrol Droid",
		GangRider => "Swoop Gang Rider",
		HunterSensor => "IG-88",
		PalaceGladiator => "Gladiator Droid",
		ProbeDroid => "Imperial Probe Droid",
		SewerSwimmer => "Sewer Swimmer",
		SewerPart => "Dianoga",
		SkyFighter => npc.DisplayName,
		StarDestroyer => "Star Destroyer",
		SuprosaLoader => "Loader Droid",
		TieFighter fighter => fighter.Viper ? "StarViper" : "TIE Fighter",
		_ => npc.GameObject.Name
	};
}
