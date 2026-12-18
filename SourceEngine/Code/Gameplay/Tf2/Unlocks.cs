using System;
using Sandbox.Npcs;

namespace Source1.Tf2;

/// <summary>
/// Host upkeep for unlocks that change their owner over time: the Eyelander's health from its heads, and the Buff
/// Banner's rage, filled by damage its owner deals and drained while it's blown.
/// </summary>
public sealed class Tf2UnlockRules : GameObjectSystem<Tf2UnlockRules>, Component.IDamageable.IEvents
{
	public Tf2UnlockRules( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishFixedUpdate, 0, Tick, "Tf2UnlockRules" );
	}

	void Tick()
	{
		if ( !Networking.IsHost || Scene.IsEditor ) return;
		Tf2Eyelander.UpdateMaxHealth( Scene );
		Tf2BuffBanner.Tick( Scene );
	}

	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e )
	{
		if ( !Networking.IsHost || !e.Victim.IsValid() || e.AcceptedDamage <= 0 ) return;
		if ( e.DamageInfo?.Attacker?.GetComponentInParent<PlayerController>() is { } player && player.GameObject.Root != e.Victim.Root )
			Tf2BuffBanner.AddRage( player, e.AcceptedDamage );
	}
}

/// <summary>
/// TF2's unlockable weapons, each its own weapon in the spawn menu. The table says which class each belongs to and which
/// stock weapon it stands in for, for game modes that keep TF2's one-weapon-per-slot loadouts.
/// </summary>
public static class Tf2Unlocks
{
	// A property, not a static field, so that hotloading picks up changes.
	static (string Name, string Class, string Replaces)[] All =>
	[
		("forceanature", "scout", "scattergun"),
		("directhit", "soldier", "rocketlauncher"),
		("blackbox", "soldier", "rocketlauncher"),
		("axtinguisher", "pyro", "fireaxe"),
		("eyelander", "demo", "bottle"),
		("ubersaw", "medic", "bonesaw"),
		("machina", "sniper", "sniperrifle"),
		("ambassador", "spy", "revolver"),
		("madmilk", "scout", "pistol_scout"),
		("warfan", "scout", "bat"),
		("buffbanner", "soldier", "shotgun_soldier"),
		("kritzkrieg", "medic", "medigun"),
		("quickfix", "medic", "medigun"),
		("vaccinator", "medic", "medigun"),
		("jarate", "sniper", "smg"),
		("tribalkukri", "sniper", "kukri"),
		("compound_bow", "sniper", "sniperrifle"),
		("sydney_sleeper", "sniper", "sniperrifle"),
		("bazaar_bargain", "sniper", "sniperrifle"),
		("pro_rifle", "sniper", "sniperrifle"),
		("tfc_sniperrifle", "sniper", "sniperrifle"),
		("pro_smg", "sniper", "smg"),
		("razorback", "sniper", "smg"),
		("croc_shield", "sniper", "smg"),
		("commandobackpack", "sniper", "smg"),
		("croc_knife", "sniper", "kukri"),
		("scimitar", "sniper", "kukri"),
	];

	static string Base( string weapon ) => weapon?.EndsWith( "_blu", StringComparison.Ordinal ) == true ? weapon[..^4] : weapon;

	/// <summary>The stock weapon an unlock takes the place of under TF2's loadout rules, such as rocketlauncher for directhit_blu.</summary>
	public static string Replaces( string weapon ) => All.FirstOrDefault( u => u.Name == Base( weapon ) ).Replaces;

	/// <summary>The class an unlock's weapon belongs to, such as soldier for directhit_blu, or null for anything else.</summary>
	public static string ClassOf( string weapon )
	{
		var name = Base( weapon );
		return All.FirstOrDefault( u => u.Name == name ).Class;
	}

	/// <summary>Run speed multiplier from what the player carries: the Eyelander's heads.</summary>
	public static float SpeedScale( PlayerController player ) =>
		player.GetComponent<BaseInventoryComponent>()?.Items.OfType<Tf2Eyelander>().FirstOrDefault() is { } sword
			? 1 + Tf2Eyelander.SpeedPerHead * MathF.Min( sword.Heads, Tf2Eyelander.MaxHeadBonus ) : 1;


}

/// <summary>
/// The Direct Hit: rockets fly 80% faster (1980) and hit 25% harder (112), with a blast 70% smaller, and mini-crit anyone
/// caught in the air.
/// </summary>
[Title( "Direct Hit" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2DirectHit : Tf2RocketLauncher
{
	const string Model = "models/weapons/c_models/c_directhit/c_directhit.mdl";

	protected override float RocketSpeed => Speed * 1.8f;
	protected override float RadiusScale => 0.3f;
	protected override bool MiniCritsAirborne => true;
	protected override string FireSound => "Weapon_RPG_DirectHit.Single";
	protected override string ExplodeSound => "Weapon_RPG_DirectHit.Explode";

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2DirectHit>( 0, "directhit", "Direct Hit", Model, "models/weapons/c_models/c_soldier_arms.mdl", w =>
		{
			w.DisplayName = "Direct Hit";
			w.HoldType = "rpg";
			w.PrimaryAmmoType = Tf2Gun.Ammo( "tf_weapon_rocketlauncher_directhit" );
			w.ClipMaxSize = 4;
			w.ReloadTime = 0.83f;
			w.PrimaryDelay = 0.8f;
			w.ProjectileDamage = 112;
			w.ExplosionRadius = Tf2Rocket.Radius * 0.3f;
			w.UsableByNpcs = false;
		}, Tf2CModel.View( "ACT_PRIMARY_VM_", Model ) );
}

/// <summary>The Black Box: three rockets a clip, and up to 20 health back for each rocket that hurts someone.</summary>
[Title( "Black Box" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2BlackBox : Tf2RocketLauncher
{
	const string Model = "models/weapons/c_models/c_blackbox/c_blackbox.mdl";

	protected override float HealOnHit => 20;
	protected override string FireSound => "Weapon_RPG_BlackBox.Single";
	protected override string ExplodeSound => "Weapon_RPG_BlackBox.Explode";

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2BlackBox>( 0, "blackbox", "Black Box", Model, "models/weapons/c_models/c_soldier_arms.mdl", w =>
		{
			w.DisplayName = "Black Box";
			w.HoldType = "rpg";
			w.PrimaryAmmoType = Tf2Gun.Ammo( "tf_weapon_rocketlauncher" );
			w.ClipMaxSize = 3;
			w.ReloadTime = 0.83f;
			w.PrimaryDelay = 0.8f;
			w.ProjectileDamage = 90;
			w.ExplosionRadius = Tf2Rocket.Radius;
			w.UsableByNpcs = false;
		}, Tf2CModel.View( "ACT_PRIMARY_VM_", Model ) );
}

/// <summary>
/// The Machina: only fires scoped, a full charge hits 15% harder (172) and goes through every player on its line, and a
/// shot that kills two or more plays TF2's "double kill" sound. Its tracer is the team's rail beam.
/// </summary>
[Title( "Machina" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Machina : Tf2SniperRifle
{
	const string Model = "models/weapons/c_models/c_dex_sniperrifle/c_dex_sniperrifle.mdl";

	protected override float FullChargeScale => 1.15f;
	protected override bool FiresUnscoped => false;
	protected override bool PenetratesWhenCharged => true;
	protected override string ShotSound => "Weapon_SniperRailgun.Single";

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2Machina>( 0, "machina", "Machina", Model, "models/weapons/c_models/c_sniper_arms.mdl", w =>
		{
			w.DisplayName = "Machina";
			w.HoldType = "rifle";
			w.UsesClips = false;
			w.PrimaryAmmoType = Tf2Gun.Ammo( "tf_weapon_sniperrifle" );
			w.PrimaryDelay = 1.5f;
			w.SecondaryDelay = 0.3f;
			w.Secondary = SecondaryFires.Zoom;
			w.UsableByNpcs = false;
			w.TracerFrequency = 1;
			w.Ballistics = w.Ballistics with { Damage = 50, Pellets = 1, Range = 8192, Radius = 0, SpreadBase = 0, SpreadGrowth = 0 };
		}, Tf2CModel.View( "ACT_PRIMARY_VM_", Model ) );

	protected override void DrawTracer( Vector3 start, Vector3 end )
	{
		var blue = Owner.IsValid() && Tf2Teams.IsBlue( Owner );
		MountedEffects.Spawn( blue ? "dxhr_sniper_rail_blue" : "dxhr_sniper_rail_red", new Transform( start, Rotation.LookAt( end - start ) ), "tf2", end );
	}
}

/// <summary>
/// The Force-A-Nature: two shells of 12 pellets at 5.4, fired twice as fast as the Scattergun. Up close it knocks its
/// target back, and fired in the air it throws the Scout backwards once per jump.
/// </summary>
[Title( "Force-A-Nature" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2ForceANature : Tf2Firearm
{
	const string Model = "models/weapons/c_models/c_double_barrel.mdl";
	// The wiki gives the 40 damage threshold, the close range and the 1.5 second wait; the push strengths are tuned by feel.
	const float KnockbackMinDamage = 40, KnockbackRange = 350, KnockbackCooldown = 1.5f, KnockbackPerDamage = 6, KnockbackLift = 250;
	const float SelfPush = 350;
	bool _jumped;
	RealTimeSince _lastKnockback = 10;

	protected override string ProfileName => "tf_weapon_scattergun";
	protected override int Reserve => 32;
	protected override string ShotSound => "Weapon_Scatter_Gun_Double.Single";

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2ForceANature>( 0, "forceanature", "Force-A-Nature", Model, "models/weapons/c_models/c_scout_arms.mdl", w =>
		{
			w.DisplayName = "Force-A-Nature";
			w.HoldType = "shotgun";
			w.PrimaryAmmoType = Tf2Gun.Ammo( "tf_weapon_scattergun" );
			w.ClipMaxSize = 2;
			w.ReloadTime = 1.4f;
			w.PrimaryDelay = 0.3125f;
			w.UsableByNpcs = false;
			w.Ballistics = w.Ballistics with { Damage = 5.4f, Pellets = 12, Range = 8192, Radius = 0, SpreadBase = Spread( 0.0675f ), SpreadGrowth = 0 };
		}, Tf2CModel.View( "ACT_ITEM2_VM_", Model ) );

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsProxy && Owner.IsValid() && Owner.IsOnGround ) _jumped = false;
	}

	protected override SceneTraceResult[] TraceVolley( int count, Vector2 spread )
	{
		var owner = Owner;
		// Fired in mid-air, the recoil throws the Scout back from his aim, once per jump.
		if ( owner.IsValid() && !owner.IsOnGround && !_jumped )
		{
			_jumped = true;
			owner.PreventGrounding( 0.2f );
			owner.Body.Velocity += -owner.EyeAngles.Forward * SelfPush;
		}

		var hits = base.TraceVolley( count, spread );
		if ( !owner.IsValid() ) return hits;
		// A close-range blast of more than 40 damage knocks a player away, at most once every 1.5 seconds.
		var from = owner.WorldPosition + Vector3.Up * (owner.CurrentHeight * 0.5f);
		foreach ( var group in hits.Where( h => h.Hit ).GroupBy( h => Tf2Hits.CharacterOf( h.GameObject ) ) )
		{
			if ( group.Key?.GetComponent<PlayerController>() is not { } target || target == owner || IsFriendly( target.GameObject ) ) continue;
			var to = target.WorldPosition + Vector3.Up * (target.CurrentHeight * 0.5f);
			var damage = group.Sum( h => Tf2Damage.Scale( Ballistics.Damage, h.Distance, Profile, Tf2Crit.None ) );
			if ( damage <= KnockbackMinDamage || from.Distance( to ) > KnockbackRange || _lastKnockback < KnockbackCooldown ) continue;
			_lastKnockback = 0;
			var away = (to - from).WithZ( 0 ).Normal;
			Knockback( target, away * MathF.Min( damage * KnockbackPerDamage, 900 ) + Vector3.Up * KnockbackLift );
		}
		return hits;
	}

	bool IsFriendly( GameObject target ) =>
		Owner.IsValid() && Tf2Teams.HasTeam( Owner ) && Tf2Teams.DispositionOf( Tf2Teams.IsBlue( Owner ), target ) == Disposition.Friendly;

	[Rpc.Host]
	static void Knockback( PlayerController target, Vector3 velocity )
	{
		if ( target.IsValid() ) Tf2Blast.Shove( target, velocity );
	}
}

/// <summary>
/// The Ambassador: 34 damage, 0.6 seconds a shot, and a headshot within 1200 units is a crit, but only once the gun has
/// settled for a second since the last shot. Until then shots spread.
/// </summary>
[Title( "Ambassador" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Ambassador : Tf2Firearm
{
	const string Model = "models/weapons/c_models/c_ambassador/c_ambassador.mdl";
	const float SettleTime = 1, HeadshotRange = 1200;
	TimeSince _sinceShot = 10;

	protected override string ProfileName => "tf_weapon_revolver";
	protected override int Reserve => 24;
	protected override string ShotSound => "Weapon_Ambassador.Single";

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2Ambassador>( 0, "ambassador", "Ambassador", Model, "models/weapons/c_models/c_spy_arms.mdl", w =>
		{
			w.DisplayName = "Ambassador";
			w.HoldType = "pistol";
			w.PrimaryAmmoType = Tf2Gun.Ammo( "tf_weapon_revolver" );
			w.ClipMaxSize = 6;
			w.ReloadTime = 1.133f;
			w.PrimaryDelay = 0.6f;
			w.UsableByNpcs = false;
			w.Ballistics = w.Ballistics with { Damage = 34, Pellets = 1, Range = 8192, Radius = 0, SpreadBase = Spread( 0.025f ), SpreadGrowth = 0 };
		}, Tf2CModel.View( "ACT_SECONDARY_VM_", Model ) );

	protected override SceneTraceResult[] TraceVolley( int count, Vector2 spread )
	{
		var attacker = AimIgnoreRoot;
		ITf2WeaponEvents.Post( x => x.OnAttacked( attacker ) );
		var settled = _sinceShot >= SettleTime;
		_sinceShot = 0;
		var aim = AimRay;
		// A settled shot goes exactly where the crosshair is.
		var ray = settled ? aim : aim with { Forward = aim.Forward.WithAimCone( spread.x, spread.y ) };
		var hit = BulletTrace( ray, Ballistics.Range, Ballistics.Radius ).UseHitboxes().Run();
		if ( !hit.Hit ) return [hit];
		var crit = settled && hit.Distance <= HeadshotRange && Tf2Hits.IsHeadshot( Scene, ray, hit, attacker ) ? Tf2Crit.Full : Tf2Damage.RollCrit( attacker, Profile );
		var damage = Tf2Damage.Scale( Ballistics.Damage, hit.Distance, Profile, crit );
		ShootBullet( hit, damage, Ballistics.Force, Tf2Damage.Tags( crit, DamageTags.Bullet ), hitboxTags: false );
		if ( hit.GameObject?.GetComponentInParent<Component.IDamageable>() is not null )
		{
			Tf2Damage.RecordDamage( attacker, damage, crit );
			if ( crit != Tf2Crit.None ) Tf2Damage.CritEffect( hit.HitPosition, crit == Tf2Crit.Mini );
		}
		return [hit];
	}
}

/// <summary>
/// The Eyelander: a 72 unit reach, no random crits, and 25 less health. Each kill takes a head: 15 more health and 8%
/// more speed, up to four heads.
/// </summary>
[Title( "Eyelander" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Eyelander : Tf2Melee
{
	const string Model = "models/weapons/c_models/c_claymore/c_claymore.mdl";
	public const float SpeedPerHead = 0.08f;
	public const int MaxHeadBonus = 4, HealthPerHead = 15;

	[Sync] public int Heads { get; set; }
	const int HealthPenalty = 25;

	static readonly Dictionary<PlayerController, int> _bonus = new();

	/// <summary>
	/// On the host: while a player carries the Eyelander their maximum health is 25 lower, plus 15 for each head up to
	/// four. Their health moves with it.
	/// </summary>
	internal static void UpdateMaxHealth( Scene scene )
	{
		if ( !Networking.IsHost ) return;
		foreach ( var player in scene.GetAllComponents<PlayerController>() )
		{
			if ( Npcs.HealthOf( player.GameObject ) is not { } health || health.Health <= 0 ) continue;
			var sword = player.GetComponent<BaseInventoryComponent>()?.Items.OfType<Tf2Eyelander>().FirstOrDefault();
			var bonus = sword is null ? 0 : HealthPerHead * Math.Min( sword.Heads, MaxHeadBonus ) - HealthPenalty;
			var change = bonus - _bonus.GetValueOrDefault( player );
			if ( change == 0 || TypeLibrary.GetType( health.GetType() )?.GetProperty( "MaxHealth" ) is not { CanWrite: true } max ) continue;
			max.SetValue( health, health.MaxHealth + change );
			health.Health = MathF.Max( 1, health.Health + change );
			_bonus[player] = bonus;
		}
		foreach ( var gone in _bonus.Keys.Where( x => !x.IsValid() ).ToList() ) _bonus.Remove( gone );
	}

	/// <summary>Forgets the bonus already applied, for a game mode that has just reset the player's maximum health.</summary>
	public static void ResetBonus( PlayerController player ) => _bonus.Remove( player );

	protected override float SwingReach => 72;
	protected override Tf2Crit RollCrit() => Tf2Damage.Boost( AimIgnoreRoot );
	protected override string MissSound( bool crit ) => crit ? "Weapon_Sword.SwingCrit" : "Weapon_Sword.Swing";

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() =>
		Define<Tf2Eyelander>( "eyelander", "Eyelander", Model, "models/weapons/c_models/c_demo_arms.mdl", "Weapon_Sword", 65, 0.8f,
			configureView: Tf2CModel.View( "ACT_VM_*_SPECIAL", Model ) );

	GameObject _target;

	// The victim is noted before the hit lands: a killed NPC is gone by the time OnHit runs.
	protected override float HitDamage( SceneTraceResult tr, ref Tf2Crit crit )
	{
		_target = Tf2Hits.CharacterOf( tr.GameObject );
		return base.HitDamage( tr, ref crit );
	}

	protected override void OnHit( SceneTraceResult tr, float damage )
	{
		var victim = _target;
		_target = null;
		if ( victim is null || !Tf2Hits.IsDead( victim ) ) return;
		Heads++;
		TakeHead();
	}

	[Rpc.Host]
	void TakeHead()
	{
		// The head's health comes from UpdateMaxHealth.
		if ( Owner.IsValid() ) HeadSound();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void HeadSound()
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( "TFPlayer.Decapitated", "tf2" ) is { } sound ) GameObject.PlaySound( sound );
	}
}

/// <summary>The Ubersaw: each hit on an enemy adds 25% ÜberCharge to the Medic's Medi Gun, but it swings 20% slower.</summary>
[Title( "Ubersaw" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Ubersaw : Tf2Melee
{
	const string Model = "models/weapons/c_models/c_ubersaw/c_ubersaw.mdl";

	protected override string HitSound( bool flesh ) => flesh ? "Weapon_UberSaw.HitFlesh" : "Weapon_BoneSaw.HitWorld";

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() =>
		Define<Tf2Ubersaw>( "ubersaw", "Ubersaw", Model, "models/weapons/c_models/c_medic_arms.mdl", "Weapon_BoneSaw", 65, 0.96f,
			configureView: Tf2CModel.View( "ACT_MELEE_VM_", Model ) );

	protected override void OnHit( SceneTraceResult tr, float damage )
	{
		if ( damage > 0 && Tf2Hits.CharacterOf( tr.GameObject ) is not null ) AddCharge();
	}

	[Rpc.Host]
	void AddCharge()
	{
		var medigun = Owner?.GetComponent<BaseInventoryComponent>()?.Items.OfType<Tf2Medigun>().FirstOrDefault();
		medigun?.AddCharge( 0.25f );
	}
}

/// <summary>The Axtinguisher: 44 damage, but a mini-crit against a burning enemy, which it puts out.</summary>
[Title( "Axtinguisher" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Axtinguisher : Tf2Melee
{
	const string Model = "models/weapons/c_models/c_axtinguisher/c_axtinguisher_pyro.mdl";

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() =>
		Define<Tf2Axtinguisher>( "axtinguisher", "Axtinguisher", Model, "models/weapons/c_models/c_pyro_arms.mdl", "Weapon_FireAxe", 44, 0.8f,
			configureView: Tf2CModel.View( "ACT_MELEE_VM_", Model ) );

	protected override float HitDamage( SceneTraceResult tr, ref Tf2Crit crit )
	{
		if ( crit == Tf2Crit.None && Tf2Hits.CharacterOf( tr.GameObject ) is { } victim && Tf2Conditions.IsBurning( victim ) ) crit = Tf2Crit.Mini;
		return base.HitDamage( tr, ref crit );
	}

	protected override void OnHit( SceneTraceResult tr, float damage )
	{
		if ( Tf2Hits.CharacterOf( tr.GameObject ) is { } victim ) PutOut( victim );
	}

	[Rpc.Host]
	static void PutOut( GameObject victim ) => Tf2Conditions.Extinguish( victim );
}
