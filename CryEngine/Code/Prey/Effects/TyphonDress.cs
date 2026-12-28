using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Prey;

/// <summary>Which of the game's effects a Typhon has, and when, by the game's own names. Sets go by a name without a dot.</summary>
internal static class TyphonDress
{
	public const string Aliens = "Characters.Aliens.";
	const string SimLabs = "LevelShared.Cinematic.SimLabs.DecontaminationAttack.";
	const string Phantom = Aliens + "Phantom.", Nightmare = Aliens + "Nightmare.", Telepath = Aliens + "Telepath.", Technopath = Aliens + "Technopath.", Cystoid = Aliens + "Cystoid.", Weaver = Aliens + "Weaver.";

	public const string MorphIn = Aliens + "Mimic.Generic.MorphIntoObject_00", MorphOut = Aliens + "Mimic.Generic.MorphOuttoObject_00," + Aliens + "Mimic.Generic.MoprhOut_Bamf_00",
		WarmUp = Phantom + "Thermal.Thermogenesis.WarmUp_01", Eruption = Phantom + "Thermal.Thermogenesis.Eruption_01",
		Doppelganger = Phantom + "Etheric.EthericDoppelganger.SpawnIn_00", Vanished = Phantom + "Etheric.EthericDoppelganger.DirectionalSmokeBlast_00",
		Footstep = Nightmare + "Footsteps.NightmareFootstep_00", CystoidBurst = Cystoid + "Explosion.Explosion", NestBurst = Cystoid + "Nest.DeathExplosion", NestSpawn = Cystoid + "Nest.CystoidSpawn",
		Dissipate = Aliens + "Apex.Tentacle.Dissipate_Lrg", Vortex = Aliens + "Poltergeist.Lift.LiftVortex", Backlash = Aliens + "Generic.Kenetic_Backlash.Medium_00",
		Raise = Weaver + "RaisePhantom.RaisePhantom", Lifted = "Player.Powers.PhantomGenesis.PhantomGenesis_HumanLift",
		RaisedPhantom = "Player.Powers.PhantomGenesis.PhantomGenesis_Appear,Player.Powers.PhantomGenesis.PhantomGenesis_AppearBase", Struck = Aliens + "Mimic.AttackBase_01",
		Husk = Aliens + "Mimic.Body.Husk", Absorbs = Aliens + "Mimic.Body.MimicBodyAbsorb", Reproduce = Aliens + "Mimic.Reproduce_01",
		Clings = SimLabs + "MimicAbsorbPersistant", Transforms = SimLabs + "MimicTransforming", Pops = SimLabs + "MimicMultiplyPop", Drains = SimLabs + "HumanHuskFluid",
		GooHit = Aliens + "Generic.Goo.GooHit_00", GooBreak = Aliens + "Generic.Goo.GooBreak_00";

	/// <summary>A cystoid glows differently once it's after someone.</summary>
	public const string Asleep = Cystoid + "Body.BodyDormant_00", Awake = Cystoid + "Body.BodyActive_00";

	/// <summary>What it wears all the time.</summary>
	public static string[] Always( TyphonKind kind ) => kind.Id switch
	{
		"mimic" or "mimicelite" => new[] { "Mimic_LifetimeEffect" },
		"phantom" => new[] { "Phantom_Body_Persist" },
		"phantomthermal" => new[] { "Phantom_ThermalBodyPersist" },
		"phantomvoltaic" => new[] { "Phantom_VoltaicBodyPersist" },
		"phantometheric" => new[] { "Phantom_EthericBodyPersist" },
		"nightmare" => new[] { "Nightmare_Smoke" },
		"telepath" => new[] { "Telepath_EyeCone" },
		"technopath" => new[] { "Technopath_EyeCone" },
		_ => Array.Empty<string>(),
	};

	public static string Death( TyphonKind kind ) => kind.Id switch
	{
		"mimic" => "Mimic_Death", "mimicelite" => "Mimic_EliteDeath", "phantom" => "Phantom_Death", "phantomthermal" => "Phantom_ThermalDeath", "phantomvoltaic" => "Phantom_VoltaicDeath",
		"phantometheric" => "Phantom_EthericDeath", "nightmare" => "Nightmare_Death", "telepath" => "Telepath_Death", "technopath" => "Technopath_Death", "poltergeist" => "Poltergeist_Death", "weaver" => "Weaver_Death",
		_ => null,
	};

	/// <summary>What a shot looks like on its way.</summary>
	public static string[] Shot( ShotLook look, bool takes, bool large ) => look switch
	{
		ShotLook.Electric when takes || large => new[] { Technopath + "ElectricAttack.ElectricCore" },
		ShotLook.Electric => new[] { Phantom + "Voltaic.ElectricBall.ElectricBall_00" },
		ShotLook.Psychic when takes => new[] { Telepath + "Projectile.CorruptProjectile" },
		ShotLook.Psychic => new[] { Telepath + "Projectile.Projectile_Core", Telepath + "Projectile.Projectile_Trail" },
		_ when large => new[] { Nightmare + "KineticBlast.Kintetic_Projectile", Nightmare + "KineticBlast.KineticTrail" },
		_ => new[] { Phantom + "Kinetic.KineticProjectile.Revision01.Projectile_Mesh_00", Phantom + "Kinetic.KineticProjectile.Revision01.Trail_01" },
	};

	/// <summary>And where it hits.</summary>
	public static string Hit( ShotLook look, bool takes, bool large ) => look switch
	{
		ShotLook.Electric when takes || large => Technopath + "EmpBlast.EmpExplosion",
		ShotLook.Electric => Phantom + "Voltaic.ElectricBlast.ElectricExplosion",
		ShotLook.Psychic => Telepath + "Projectile.Projectile_Explosion",
		_ when large => Nightmare + "KineticBlast.Kinetic_Explosion",
		_ => Phantom + "Kinetic.KineticProjectile.Kenetic_Explosion_00",
	};

	/// <summary>Whether what it shoots is the larger of its kind.</summary>
	public static bool Large( TyphonKind kind ) => kind.Id is "nightmare" or "technopath";

	/// <summary>All that it may need, to have it ready in time.</summary>
	public static IEnumerable<string> All( TyphonKind kind )
	{
		var all = Always( kind ).ToList();
		if ( Death( kind ) is { } death )
			all.Add( death );
		foreach ( var move in kind.Moves )
		{
			if ( move.Kind is MoveKind.Shoot or MoveKind.Control )
			{
				all.AddRange( Shot( move.Shot, move.Kind == MoveKind.Control, Large( kind ) ) );
				all.Add( Hit( move.Shot, move.Kind == MoveKind.Control, Large( kind ) ) );
			}
		}
		if ( kind.Id.StartsWith( "phantom" ) )
			all.AddRange( new[] { "Phantom_ShiftStart", "Phantom_ShiftOut", "Phantom_AttackGlow", "Phantom_AttackJitter" } );
		all.AddRange( kind.Id switch
		{
			"mimic" or "mimicelite" => new[] { "Mimic_Glitch", MorphIn, Husk, Absorbs, Clings, Transforms, Pops, Drains }.Concat( MorphOut.Split( ',' ) ).ToArray(),
			"phantomthermal" => new[] { "Phantom_Thermogenesis", WarmUp, Eruption },
			"phantomvoltaic" => new[] { "Phantom_VoltaicAttackGlow" },
			"phantometheric" => new[] { Doppelganger, Vanished },
			"nightmare" => new[] { Footstep, Nightmare + "Attacks.ChargeWindUp" },
			"telepath" => new[] { Telepath + "Cast.CorruptCast", "Telepath_RepelBlast", "Telepath_RepelBlast_Cast", "Telepath_PsycoshockCasting", "Telepath_PsycoshockBlast" },
			"technopath" => new[] { Technopath + "Cast.CorruptCast", Technopath + "ElectricAttack.ElectricalAttack_WarmUp", "Telepath_RepelBlast", "Telepath_RepelBlast_Cast" },
			"poltergeist" => new[] { "Poltergeist_Appear", "Poltergeist_Disappear", "Poltergeist_Cast", Vortex, Backlash },
			"weaver" => new[] { "Weaver_ShieldStart", "Weaver_ShieldBurst", Weaver + "ExcreteCystoid.ExcreteCystoid", Raise, Lifted, Weaver + "Cast.BodyCast", Weaver + "Cast.AttackCast" }.Concat( RaisedPhantom.Split( ',' ) ).ToArray(),
			"cystoid" => new[] { Awake, Asleep, CystoidBurst },
			"cystoidnest" => new[] { NestSpawn, NestBurst },
			"apextentacle" => new[] { Dissipate },
			_ => Array.Empty<string>(),
		} );
		return all.Distinct();
	}

	/// <summary>Whether it's one of several that are about to be torn apart.</summary>
	public static bool Splits( Move move ) => move.Name.StartsWith( "split" );

	/// <summary>A move begins. Whether it has effects of its own.</summary>
	public static void Begin( Typhon npc, Move move )
	{
		var on = npc.Effects;
		int count = npc.ActionCount;
		float last = npc.Shown.LastBegins / move.Rate, hit = move.Hits.Length > 0 ? last + move.Hits[^1] / move.Rate : last;
		bool During() => npc.IsValid() && npc.ActionCount == count && !npc.Dying;
		var id = npc.Kind.Id;
		if ( id.StartsWith( "phantom" ) )
		{
			switch ( move.Kind )
			{
				case MoveKind.Shift or MoveKind.Aside or MoveKind.Double:
					on.Show( "Phantom_ShiftStart", 0, MathF.Max( last, 0.3f ) );
					on.Show( "Phantom_ShiftOut", last, 1.5f, () => !npc.Dying );
					break;
				case MoveKind.Shoot:
					on.Show( id == "phantomvoltaic" ? "Phantom_VoltaicAttackGlow" : "Phantom_AttackGlow", 0, hit, During );
					break;
				case MoveKind.Blast:
					on.Show( "Phantom_Thermogenesis", 0, hit, During );
					break;
				case MoveKind.Strike:
					on.Show( "Phantom_AttackJitter", 0, hit, During );
					break;
			}
			return;
		}

		if ( Splits( move ) )
		{
			// Until it's torn off the others, which is what it hits at last
			on.ShowAt( Clings, "fx_bodypersist", 0, hit, During );
			on.ShowAt( Transforms, "fx_head", 0.2f, hit - 0.2f, During );
			for ( float at = 0.3f; at < hit; at += 0.6f )
				on.Show( "Mimic_Glitch", at, 0.5f, During );
			return;
		}

		switch ( id, move.Kind )
		{
			case ("mimic" or "mimicelite", MoveKind.Feed):
				on.ShowAt( Clings, "fx_bodypersist", 0, npc.Shown.Length / move.Rate, During );
				break;
			case ("nightmare", MoveKind.Shoot):
				on.ShowAt( Nightmare + "Attacks.ChargeWindUp", "fx_attachUpperChest", 0, hit, During );
				break;
			case ("telepath", MoveKind.Shoot or MoveKind.Control):
				on.ShowAt( Telepath + "Cast.CorruptCast", "fx_attachFrontFace", 0, hit, During );
				break;
			case ("technopath", MoveKind.Shoot):
				on.ShowAt( Technopath + "ElectricAttack.ElectricalAttack_WarmUp", "fx_attachFrontFace", 0, hit, During );
				break;
			case ("technopath", MoveKind.Control):
				on.ShowAt( Technopath + "Cast.CorruptCast", "fx_attachFrontFace", 0, hit, During );
				break;
			case ("telepath" or "technopath", MoveKind.Blast):
				on.Show( "Telepath_RepelBlast_Cast", 0, hit, During );
				on.Show( "Telepath_RepelBlast", hit, 2, During );
				break;
			case ("telepath", MoveKind.Shock):
				on.Show( "Telepath_PsycoshockCasting", 0, hit, During );
				on.Show( "Telepath_PsycoshockBlast", hit, 2, () => !npc.Dying );
				break;
			case ("poltergeist", MoveKind.Throw or MoveKind.Lift):
				on.Show( "Poltergeist_Cast", 0, hit, During );
				break;
			case ("weaver", MoveKind.Spawn):
				on.ShowAt( Weaver + "ExcreteCystoid.ExcreteCystoid", "fx_attachmidchest_01", 0, hit, During );
				break;
			case ("weaver", MoveKind.Raise):
				// It gathers itself, and keeps at it for as long as the body is in the air
				on.ShowAt( Weaver + "Cast.BodyCast", "fx_attachmidchest_01", hit - 1.2f, 2, () => npc.IsValid() && !npc.Dying, 0.8f, 0.2f );
				on.ShowAt( Weaver + "Cast.AttackCast", "fx_attachmidchest_01", hit - 0.4f, 1.6f, During, 0.7f );
				break;
			case ("cystoidnest", MoveKind.Spawn):
				on.ShowAt( NestSpawn, "Helper_Spawn1", hit, 2, During );
				break;
		}
	}
}
