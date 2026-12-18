using System;
using Sandbox.Npcs;

namespace Source1.Tf2;

/// <summary>Conditions TF2's weapons put on characters, as flags a character can carry at once.</summary>
[Flags]
/// <summary>The three kinds of damage the Vaccinator resists.</summary>
public enum Tf2Resist { Bullet, Blast, Fire }

[Flags]
public enum Tf2Cond
{
	None = 0,
	/// <summary>Invulnerable, from a Medi Gun's ÜberCharge.</summary>
	Ubercharged = 1 << 0,
	/// <summary>Every hit is a critical hit, from the Kritzkrieg.</summary>
	CritBoosted = 1 << 1,
	/// <summary>Every hit is at least a mini-crit, from the Buff Banner.</summary>
	MiniCritBoosted = 1 << 2,
	/// <summary>Soaked in Jarate: takes mini-crits.</summary>
	Jarated = 1 << 3,
	/// <summary>Soaked in Mad Milk: whoever hurts them heals.</summary>
	Milked = 1 << 4,
	/// <summary>Marked by the Fan O'War: takes mini-crits.</summary>
	MarkedForDeath = 1 << 5,
	/// <summary>Losing health over time, from the Tribalman's Shiv.</summary>
	Bleeding = 1 << 6,
	/// <summary>Afterburn, run by <see cref="Tf2Conditions"/>.</summary>
	Burning = 1 << 7,
	/// <summary>The Quick-Fix's Megaheal: knockback can't move them.</summary>
	Megaheal = 1 << 8,
	/// <summary>A Vaccinator beam's 10% resistance to bullets, blasts or fire.</summary>
	BulletResist = 1 << 9,
	BlastResist = 1 << 10,
	FireResist = 1 << 11,
	/// <summary>A Vaccinator bubble: 75% less damage of that kind, and no crits of it.</summary>
	BulletShield = 1 << 12,
	BlastShield = 1 << 13,
	FireShield = 1 << 14,
}

/// <summary>
/// Timed conditions on players and NPCs. The host keeps the timers and applies the rules the TF2 wiki describes:
/// Jarate and a Fan O'War mark make hits mini-crits (1.35 times the damage), Mad Milk gives attackers 60% of the damage
/// back as health, and bleeding takes 4 health every half second. Every client gets each character's flags to show them:
/// the Über skin, Jarate's yellow and drips, overhead icons and crit and buff glows.
/// </summary>
public sealed class Tf2Status : GameObjectSystem<Tf2Status>, Component.IDamageable.IEvents
{
	public const float BleedDamage = 4, BleedInterval = 0.5f, MilkHeal = 0.6f, MiniCritScale = 1.35f;

	sealed class Timer
	{
		/// <summary>Seconds left; below zero lasts until removed.</summary>
		public float Remaining;
		public GameObject Provider;
		public BaseCombatWeapon Weapon;
		public RealTimeUntil NextTick;
	}

	// Host: the timers. Everyone: the flags the host last sent, and the effects showing them.
	readonly Dictionary<GameObject, Dictionary<Tf2Cond, Timer>> _timers = new();
	readonly Dictionary<GameObject, Tf2Cond> _flags = new();
	readonly Dictionary<GameObject, Looks> _looks = new();
	RealTimeUntil _resend;

	sealed class Looks
	{
		public Tf2Cond Shown;
		public readonly Dictionary<Tf2Cond, GameObject> Effects = new();
		public string BaseSkin;
	}

	public Tf2Status( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishFixedUpdate, 1, Tick, "Tf2Status" );
		Listen( Stage.FinishUpdate, 20, UpdateLooks, "Tf2Status.Looks" );
	}

	/// <summary>Whether <paramref name="target"/> has the condition, on any machine.</summary>
	public static bool Has( GameObject target, Tf2Cond cond ) =>
		Current is { } system && target.IsValid() && system._flags.TryGetValue( target, out var flags ) && (flags & cond) != 0;

	public static Tf2Cond Of( GameObject target ) =>
		Current is { } system && target.IsValid() && system._flags.TryGetValue( target, out var flags ) ? flags : Tf2Cond.None;

	/// <summary>
	/// Gives <paramref name="target"/> a condition on the host for <paramref name="seconds"/>, or keeps it longer if they
	/// already have it. Below zero it lasts until <see cref="Remove"/>. An ÜberCharged character can't be soaked, marked or cut.
	/// </summary>
	public static void Add( GameObject target, Tf2Cond cond, float seconds, GameObject provider = null, BaseCombatWeapon weapon = null )
	{
		if ( Current is not { } system || !Networking.IsHost || !target.IsValid() ) return;
		const Tf2Cond debuffs = Tf2Cond.Jarated | Tf2Cond.Milked | Tf2Cond.MarkedForDeath | Tf2Cond.Bleeding;
		if ( (cond & debuffs) != 0 && Has( target, Tf2Cond.Ubercharged ) ) return;
		if ( !system._timers.TryGetValue( target, out var timers ) ) system._timers[target] = timers = new();
		if ( !timers.TryGetValue( cond, out var timer ) ) timers[cond] = timer = new Timer { NextTick = BleedInterval };
		timer.Remaining = seconds < 0 || timer.Remaining < 0 ? -1 : MathF.Max( timer.Remaining, seconds );
		timer.Provider = provider;
		timer.Weapon = weapon;
		system.Publish( target );
	}

	public static void Remove( GameObject target, Tf2Cond cond )
	{
		if ( Current is not { } system || !Networking.IsHost || !target.IsValid() ) return;
		if ( system._timers.TryGetValue( target, out var timers ) && timers.Remove( cond ) ) system.Publish( target );
	}

	/// <summary>Who gave the condition, such as the Pyro whose flames are burning them.</summary>
	public static GameObject ProviderOf( GameObject target, Tf2Cond cond ) =>
		Current is { } system && system._timers.TryGetValue( target, out var timers ) && timers.TryGetValue( cond, out var timer ) ? timer.Provider : null;

	void Publish( GameObject target )
	{
		var flags = Tf2Cond.None;
		if ( _timers.TryGetValue( target, out var timers ) )
			foreach ( var cond in timers.Keys ) flags |= cond;
		if ( _flags.GetValueOrDefault( target ) == flags ) return;
		SendFlags( target, flags );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void SendFlags( GameObject target, Tf2Cond flags )
	{
		if ( Current is not { } system || !target.IsValid() ) return;
		var before = system._flags.GetValueOrDefault( target );
		if ( flags == Tf2Cond.None ) system._flags.Remove( target );
		else system._flags[target] = flags;
		if ( !Application.IsDedicatedServer ) ConditionSounds( target, before, flags );
	}

	/// <summary>TF2's sounds as a condition starts or ends.</summary>
	static void ConditionSounds( GameObject target, Tf2Cond before, Tf2Cond after )
	{
		var added = after & ~before;
		var removed = before & ~after;
		void Play( string name )
		{
			if ( Sounds.Sound( name, "tf2" ) is { } sound ) Sound.Play( sound, target.WorldPosition );
		}
		if ( (added & Tf2Cond.CritBoosted) != 0 ) Play( "TFPlayer.CritBoostOn" );
		if ( (removed & Tf2Cond.CritBoosted) != 0 ) Play( "TFPlayer.CritBoostOff" );
		if ( (added & Tf2Cond.MarkedForDeath) != 0 ) Play( "Weapon_Marked_for_Death.Initial" );
		if ( (added & Tf2Cond.MiniCritBoosted) != 0 ) Play( "Weapon_BuffBanner.BuffOn" );
		if ( (removed & Tf2Cond.MiniCritBoosted) != 0 ) Play( "Weapon_BuffBanner.BuffOff" );
		if ( (added & Tf2Cond.Megaheal) != 0 ) Play( "TFPlayer.MegaHealOn" );
		if ( (removed & Tf2Cond.Megaheal) != 0 ) Play( "TFPlayer.MegaHealOff" );
		const Tf2Cond shields = Tf2Cond.BulletShield | Tf2Cond.BlastShield | Tf2Cond.FireShield;
		if ( (added & shields) != 0 ) Play( "WeaponMedigun_Vaccinator.InvulnerableOn" );
		if ( (removed & shields) != 0 && (after & shields) == 0 ) Play( "WeaponMedigun_Vaccinator.InvulnerableOff" );
	}

	void Tick()
	{
		if ( !Networking.IsHost || Scene.IsEditor ) return;
		foreach ( var (target, timers) in _timers.ToList() )
		{
			if ( !target.IsValid() || Npcs.HealthOf( target ) is not { Health: > 0 } )
			{
				_timers.Remove( target );
				if ( target.IsValid() ) Publish( target );
				else _flags.Remove( target );
				continue;
			}
			foreach ( var (cond, timer) in timers.ToList() )
			{
				if ( cond == Tf2Cond.Bleeding && timer.NextTick <= 0 )
				{
					timer.NextTick = BleedInterval;
					Bleed( target, timer );
				}
				if ( timer.Remaining < 0 ) continue;
				timer.Remaining -= Time.Delta;
				if ( timer.Remaining <= 0 ) timers.Remove( cond );
			}
			if ( timers.Count == 0 ) _timers.Remove( target );
			Publish( target );
		}
		// Players who join late get everyone's conditions.
		if ( _resend <= 0 )
		{
			_resend = 2;
			foreach ( var (target, flags) in _flags.ToList() )
				if ( target.IsValid() ) SendFlags( target, flags );
		}
	}

	static void Bleed( GameObject target, Timer timer )
	{
		var position = target.WorldPosition + Vector3.Up * 48;
		var info = new DamageInfo { Damage = BleedDamage, Position = position, Attacker = timer.Provider.IsValid() ? timer.Provider : target,
			Weapon = timer.Weapon.IsValid() ? timer.Weapon.GameObject : null };
		info.Tags.Add( "bleed" );
		foreach ( var victim in target.GetComponents<Component.IDamageable>() ) victim.OnDamage( info );
		BleedEffect( position );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BleedEffect( Vector3 position )
	{
		if ( !Application.IsDedicatedServer ) MountedEffects.Spawn( "blood_impact_red_01", new Transform( position ), "tf2" );
	}

	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( !Networking.IsHost || !e.Victim.IsValid() || e.DamageInfo is not { } info ) return;
		MiniCrit( e, info );
		Resist( e, info );
		// Holding a Bushwacka makes its wielder take 20% more; Darwin's Danger Shield halves fire.
		if ( Tf2Bushwacka.IsHeldBy( e.Victim ) ) e.AcceptedDamage *= Tf2Bushwacka.Vulnerability;
		if ( ResistKind( info ) == Tf2Resist.Fire && Tf2SniperWearable.WornBy<Tf2DangerShield>( e.Victim ) is not null ) e.AcceptedDamage *= Tf2DangerShield.FireScale;
	}

	/// <summary>Jarate and a mark turn any hit from someone else that isn't already a crit into a mini-crit.</summary>
	static void MiniCrit( Component.IDamageable.DamageEvent e, DamageInfo info )
	{
		if ( !Has( e.Victim, Tf2Cond.Jarated | Tf2Cond.MarkedForDeath ) ) return;
		if ( info.Tags.Has( Tf2DamageTags.Critical ) || info.Tags.Has( Tf2DamageTags.MiniCritical ) ) return;
		if ( info.Attacker.IsValid() && info.Attacker.Root == e.Victim.Root ) return;
		// The Bushwacka crits whenever it would mini-crit.
		var full = Tf2Bushwacka.IsHeldBy( info.Attacker?.GetComponentInParent<PlayerController>()?.GameObject );
		e.AcceptedDamage *= full ? Tf2Damage.CritMultiplier : MiniCritScale;
		info.Tags.Add( full ? Tf2DamageTags.Critical : Tf2DamageTags.MiniCritical );
		Tf2Damage.CritEffect( info.Position, !full );
	}

	public const float PassiveResist = 0.1f, ShieldResist = 0.75f;

	/// <summary>The Vaccinator resistance and bubble conditions for one kind of damage.</summary>
	public static (Tf2Cond Passive, Tf2Cond Shield) ResistFlags( Tf2Resist kind ) => kind switch
	{
		Tf2Resist.Bullet => (Tf2Cond.BulletResist, Tf2Cond.BulletShield),
		Tf2Resist.Blast => (Tf2Cond.BlastResist, Tf2Cond.BlastShield),
		_ => (Tf2Cond.FireResist, Tf2Cond.FireShield)
	};

	/// <summary>Which Vaccinator resistance a hit counts against: bullets, explosions or fire.</summary>
	public static Tf2Resist? ResistKind( DamageInfo info ) =>
		info.Tags.Has( DamageTags.Bullet ) ? Tf2Resist.Bullet
		: info.Tags.Has( DamageTags.Explosion ) ? Tf2Resist.Blast
		: info.Tags.Has( "burn" ) ? Tf2Resist.Fire : null;

	/// <summary>A Vaccinator bubble takes 75% off a hit of its kind and cancels any crit; its beam alone takes 10%.</summary>
	static void Resist( Component.IDamageable.DamageEvent e, DamageInfo info )
	{
		if ( ResistKind( info ) is not { } kind ) return;
		var (passive, shield) = ResistFlags( kind );
		if ( Has( e.Victim, shield ) )
		{
			if ( info.Tags.Has( Tf2DamageTags.Critical ) ) e.AcceptedDamage /= Tf2Damage.CritMultiplier;
			else if ( info.Tags.Has( Tf2DamageTags.MiniCritical ) ) e.AcceptedDamage /= Tf2Damage.MiniCritMultiplier;
			e.AcceptedDamage *= 1 - ShieldResist;
		}
		else if ( Has( e.Victim, passive ) ) e.AcceptedDamage *= 1 - PassiveResist;
	}

	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e )
	{
		if ( !Networking.IsHost || !e.Victim.IsValid() || e.AcceptedDamage <= 0 ) return;
		// Mad Milk: whoever hurts them gets 60% of it back.
		if ( Has( e.Victim, Tf2Cond.Milked ) && e.DamageInfo?.Attacker is { } attacker && attacker.Root != e.Victim.Root )
			Tf2Hits.HealOwner( attacker, e.AcceptedDamage * MilkHeal );
	}

	// ---- Looks, on every client ----

	/// <summary>The colour a character's body is tinted with for its conditions: Jarate's yellow.</summary>
	public static Color TintOf( GameObject target ) => Has( target, Tf2Cond.Jarated ) ? new Color( 1f, 0.85f, 0.2f ) : Color.White;

	void UpdateLooks()
	{
		if ( Application.IsDedicatedServer || Scene.IsEditor ) return;
		foreach ( var target in _flags.Keys.Concat( _looks.Keys ).Distinct().ToList() )
		{
			if ( !target.IsValid() )
			{
				if ( _looks.Remove( target, out var gone ) ) foreach ( var effect in gone.Effects.Values ) effect?.Destroy();
				_flags.Remove( target );
				continue;
			}
			var flags = _flags.GetValueOrDefault( target );
			if ( !_looks.TryGetValue( target, out var looks ) )
			{
				if ( flags == Tf2Cond.None ) continue;
				_looks[target] = looks = new Looks();
			}
			if ( looks.Shown != flags ) Show( target, looks, flags );
			UpdateNpcBody( target, looks, flags );
			if ( flags == Tf2Cond.None && looks.Effects.Count == 0 && looks.BaseSkin is null ) _looks.Remove( target );
		}
	}

	void Show( GameObject target, Looks looks, Tf2Cond flags )
	{
		var player = target.GetComponent<PlayerController>();
		var blue = player.IsValid() ? Tf2Teams.HasTeam( player ) && Tf2Teams.IsBlue( player ) : target.Name.Contains( "blu", StringComparison.OrdinalIgnoreCase );
		var local = player.IsValid() && !player.IsProxy;
		var height = player.IsValid() ? player.CurrentHeight : target.GetBounds().Size.z;
		foreach ( var cond in Enum.GetValues<Tf2Cond>() )
		{
			if ( cond == Tf2Cond.None ) continue;
			var want = (flags & cond) != 0;
			if ( want == looks.Effects.ContainsKey( cond ) ) continue;
			if ( !want )
			{
				if ( looks.Effects.Remove( cond, out var old ) ) old?.Destroy();
				continue;
			}
			// The local player doesn't see their own overhead icons or the glow around them, as in TF2.
			var (name, offset) = cond switch
			{
				Tf2Cond.Jarated => ("peejar_drips", Vector3.Zero),
				Tf2Cond.Milked => ("peejar_drips_milk", Vector3.Zero),
				Tf2Cond.MarkedForDeath when !local => ("mark_for_death", Vector3.Up * (height + 56)),
				Tf2Cond.CritBoosted when !local => (blue ? "critgun_weaponmodel_blu" : "critgun_weaponmodel_red", Vector3.Up * (height * 0.5f)),
				Tf2Cond.MiniCritBoosted => (blue ? "soldierbuff_blue_buffed" : "soldierbuff_red_buffed", Vector3.Zero),
				Tf2Cond.Megaheal => (blue ? "medic_megaheal_blue" : "medic_megaheal_red", Vector3.Zero),
				Tf2Cond.BulletResist when !local => ("medic_resist_bullet", Vector3.Up * (height + 24)),
				Tf2Cond.BlastResist when !local => ("medic_resist_blast", Vector3.Up * (height + 24)),
				Tf2Cond.FireResist when !local => ("medic_resist_fire", Vector3.Up * (height + 24)),
				Tf2Cond.BulletShield => ($"vaccinator_{(blue ? "blue" : "red")}_buff1", Vector3.Up * (height * 0.5f)),
				Tf2Cond.BlastShield => ($"vaccinator_{(blue ? "blue" : "red")}_buff2", Vector3.Up * (height * 0.5f)),
				Tf2Cond.FireShield => ($"vaccinator_{(blue ? "blue" : "red")}_buff3", Vector3.Up * (height * 0.5f)),
				_ => (null, Vector3.Zero)
			};
			var effect = (cond & Shields) != 0 ? Bubble( target, blue, height, local, name )
				: name is null ? null : MountedEffects.Attach( name, target, "tf2", new Transform( offset ) );
			looks.Effects[cond] = effect;
			// Jarate also shows its jar above the head.
			if ( cond == Tf2Cond.Jarated && !local && MountedEffects.Attach( "peejar_icon", target, "tf2", new Transform( Vector3.Up * (height + 24) ) ) is { } icon )
				icon.SetParent( effect.IsValid() ? effect : target );
		}
		looks.Shown = flags;
	}

	const Tf2Cond Shields = Tf2Cond.BulletShield | Tf2Cond.BlastShield | Tf2Cond.FireShield;

	/// <summary>
	/// A Vaccinator bubble: the team-coloured shield around the character, which the player inside doesn't see, and the
	/// resistance's sparkle.
	/// </summary>
	static GameObject Bubble( GameObject target, bool blue, float height, bool local, string sparkle )
	{
		var bubble = new GameObject( target, true, "Vaccinator bubble" ) { NetworkMode = NetworkMode.Never };
		bubble.LocalPosition = Vector3.Zero;
		if ( !local && Model.Load( "mount://tf2/models/effects/resist_shield/resist_shield.mdl.vmdl" ) is { IsError: false } model )
		{
			var renderer = bubble.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.MaterialGroup = blue ? "Skin 1" : "Skin 0";
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}
		if ( MountedEffects.Attach( sparkle, target, "tf2", new Transform( Vector3.Up * (height * 0.5f) ) ) is { } effect ) effect.SetParent( bubble );
		return bubble;
	}

	/// <summary>
	/// NPCs have no player body to drive, so their Über skin and Jarate tint are set here. TF2 models carry the Über
	/// skins two after the team's (Skin 2 RED, Skin 3 BLU).
	/// </summary>
	static void UpdateNpcBody( GameObject target, Looks looks, Tf2Cond flags )
	{
		if ( target.GetComponent<PlayerController>().IsValid() ) return;
		if ( target.GetComponentInChildren<SkinnedModelRenderer>() is not { Model: { } model } renderer ) return;
		var uber = (flags & Tf2Cond.Ubercharged) != 0;
		if ( uber && looks.BaseSkin is null && model.MaterialGroupCount >= 4 )
		{
			looks.BaseSkin = renderer.MaterialGroup ?? "Skin 0";
			var team = looks.BaseSkin.EndsWith( '1' ) ? 1 : 0;
			renderer.MaterialGroup = $"Skin {team + 2}";
		}
		else if ( !uber && looks.BaseSkin is not null )
		{
			renderer.MaterialGroup = looks.BaseSkin;
			looks.BaseSkin = null;
		}
		var tint = TintOf( target );
		foreach ( var part in target.GetComponentsInChildren<ModelRenderer>() )
			if ( part.Tint != tint ) part.Tint = tint;
	}
}
