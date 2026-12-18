using System;
using Sandbox.Npcs;

namespace Source1.Tf2;

/// <summary>
/// A TF2 melee weapon: the swing lands 0.2 seconds after it starts, reaching about 48 units, with TF2's melee random
/// crits (15% to 60%, per the TF2 wiki) and the weapon's own hit, miss and crit sounds.
/// One class serves every melee weapon; each one's numbers come from its TF2 weapon script.
/// </summary>
[Title( "TF2 Melee" )]
[Category( "Team Fortress 2" )]
public class Tf2Melee : MeleeWeapon
{
	static readonly BBox SwingHull = new( new Vector3( -18 ), new Vector3( 18 ) );
	public const float Reach = 48;

	/// <summary>The weapon's sound script prefix, such as Weapon_Bat: .Miss, .HitFlesh, .HitWorld and .MissCrit follow it.</summary>
	[Property] public string SoundPrefix { get; set; }
	/// <summary>Seconds between swings (TimeFireDelay).</summary>
	[Property] public float CycleTime { get; set; } = 0.8f;
	/// <summary>Seconds from the start of a swing until it hits (SmackDelay).</summary>
	[Property] public float SmackDelay { get; set; } = 0.2f;
	/// <summary>The Heavy's Fists: primary punches left and secondary right, each with its own animation.</summary>
	[Property] public bool Punches { get; set; }

	TimeUntil _smack;
	bool _smackPending;
	Tf2Crit _crit;
	bool _rightPunch;

	internal override bool ShouldPlayIdle => true;
	public override bool CanPrimaryAttack() => base.CanPrimaryAttack() && !Tf2SpyState.BlocksAttack( Owner );

	public override bool CanSecondaryAttack() => Punches && CanPrimaryAttack();
	public override void SecondaryAttack() { if ( Punches ) Swing( right: true ); }
	public override void PrimaryAttack() => Swing( right: false );
	public override void DrawCrosshair( Painter painter, Vector2 center ) => Tf2Hud.Crosshair( this, painter, center, Scene.Camera.ScreenRect.Height );

	/// <summary>The swing's whoosh. Swords name theirs Swing and SwingCrit.</summary>
	protected virtual string MissSound( bool crit ) => crit ? $"{SoundPrefix}.MissCrit" : $"{SoundPrefix}.Miss";
	protected virtual string HitSound( bool flesh ) => flesh ? $"{SoundPrefix}.HitFlesh" : $"{SoundPrefix}.HitWorld";

	/// <summary>How far the swing reaches: 48, or 72 for the Demoman's swords.</summary>
	protected virtual float SwingReach => Reach;

	protected virtual Tf2Crit RollCrit() => Tf2Damage.RollCrit( AimIgnoreRoot, Tf2WeaponProfile.Melee );

	void Swing( bool right )
	{
		if ( _smackPending ) return;
		ITf2WeaponEvents.Post( x => x.OnAttacked( Owner?.GameObject ) );
		SetNextPrimaryFire( CycleTime );
		SetNextSecondaryFire( CycleTime );
		_crit = RollCrit();
		_rightPunch = right;
		OnSwingStart();
		SwingStartEffects( SwingClip( right ), _crit == Tf2Crit.Full );
		if ( SmackDelay <= 0 ) Smack();
		else
		{
			_smack = SmackDelay;
			_smackPending = true;
		}
	}

	/// <summary>Called as the swing starts, before the crit is used: the knife decides a backstab here.</summary>
	protected virtual void OnSwingStart() { }

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( IsProxy ) return;
		if ( _smackPending && _smack )
		{
			_smackPending = false;
			if ( Owner.IsValid() ) Smack();
		}
		UpdateOwner();
	}

	/// <summary>Runs each frame on the weapon's owner, for weapons that react to what they're aimed at.</summary>
	protected virtual void UpdateOwner() { }

	/// <summary>A line out to the reach, then a box the size of the swing if the line missed.</summary>
	protected SceneTraceResult SwingTrace()
	{
		var aim = AimRay;
		var trace = Scene.Trace.Ray( aim, SwingReach ).IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "trigger", "projectile" );
		var tr = trace.Run();
		if ( !tr.Hit ) tr = trace.Size( SwingHull ).Run();
		tr.Direction = aim.Forward;
		return tr;
	}

	protected bool IsFriendly( GameObject target )
	{
		var owner = Owner;
		return owner.IsValid() && Tf2Teams.HasTeam( owner ) && Tf2Teams.DispositionOf( Tf2Teams.IsBlue( owner ), target ) == Disposition.Friendly;
	}

	void Smack()
	{
		var tr = SwingTrace();
		var aim = AimRay;
		// No damage to teammates, as in TF2.
		var friendly = tr.Hit && IsFriendly( tr.GameObject );
		var damage = friendly ? 0 : HitDamage( tr, ref _crit );
		SmackEffects( new ShotEffect( tr.HitPosition, tr.Hit, tr.Normal, tr.GameObject, tr.Surface, aim.Position ), _crit == Tf2Crit.Full, IsFlesh( tr.GameObject ) );
		if ( !tr.Hit || friendly ) return;
		ShootBullet( tr, damage, 1000, Tf2Damage.Tags( _crit, DamageTags.Melee ), hitboxTags: false );
		Tf2Damage.RecordDamage( AimIgnoreRoot, damage, _crit );
		OnHit( tr, damage );
	}

	/// <summary>The damage of a hit, after crits. The knife's backstab overrides this.</summary>
	protected virtual float HitDamage( SceneTraceResult tr, ref Tf2Crit crit ) => Tf2Damage.Scale( Damage, 0, Tf2WeaponProfile.Melee, crit );

	protected virtual void OnHit( SceneTraceResult tr, float damage ) { }

	internal static bool IsFlesh( GameObject target ) =>
		target.IsValid() && (target.GetComponentInParent<PlayerController>().IsValid() || Npcs.HealthOf( target ) is not null);

	/// <summary>The clip for this swing: SWINGHARD for a crit, else a center swing, or the Fists' left or right punch.</summary>
	protected virtual string SwingClip( bool right ) => null;

	internal string FindClip( string activity )
	{
		if ( WeaponModel is not SourceViewModel { Renderer.Model: { } model } view ) return null;
		var lookup = ModelSequences.Of( model );
		var seed = Game.Random.Int( 0, 1000 );
		return (view.Prefixed( activity ) is { } prefixed ? lookup.PickActivity( prefixed, seed ) : null) ?? lookup.PickActivity( activity, seed );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void SwingStartEffects( string clip, bool crit )
	{
		if ( WeaponModel is SourceViewModel view )
		{
			var chosen = crit ? FindClip( "ACT_VM_SWINGHARD" ) : null;
			chosen ??= Punches ? FindClip( _rightPunch ? "ACT_VM_HITRIGHT" : "ACT_VM_HITLEFT" ) : null;
			chosen ??= clip ?? FindClip( "ACT_VM_HITCENTER" );
			if ( chosen is not null ) view.PlayMeleeSwing( chosen );
			else view.OnAttack( Vector3.Zero, Vector3.Zero );
		}
		else WeaponModel?.OnAttack( null, null );
		PostWeaponEvent( WeaponEvents.Attack );
		if ( Application.IsDedicatedServer ) return;
		var whoosh = MissSound( crit );
		if ( Sounds.Sound( whoosh, "tf2" ) is { } sound ) GameObject.PlaySound( sound );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void SmackEffects( ShotEffect shot, bool crit, bool flesh )
	{
		if ( Application.IsDedicatedServer || !shot.Hit ) return;
		if ( crit && flesh )
		{
			if ( Sounds.Sound( "TFPlayer.CritHit", "tf2" ) is { } hit ) Sound.Play( hit, shot.HitPosition );
			MountedEffects.Spawn( "crit_text", new Transform( shot.HitPosition + Vector3.Up * 16 ), "tf2" );
		}
		var name = HitSound( flesh );
		if ( Sounds.Sound( name, "tf2" ) is { } sound ) Sound.Play( sound, shot.HitPosition );
	}

	/// <summary>One stock melee weapon, RED and BLU, configured from its TF2 script.</summary>
	internal static IEnumerable<EntityDefinition> Define<T>( string name, string title, string worldModel, string viewModel, string sounds,
		float damage, float cycle, float smack = 0.2f, Action<T> configure = null, Action<SourceViewModel> configureView = null ) where T : Tf2Melee, new() =>
		TeamWeapons.Pair<T>( 2, name, title, worldModel, viewModel, w =>
		{
			w.DisplayName = title;
			w.HoldType = "melee";
			w.UsesAmmo = false;
			w.UsableByNpcs = false;
			w.SoundPrefix = sounds;
			w.Damage = damage;
			w.CycleTime = cycle;
			w.SmackDelay = smack;
			w.Range = Reach;
			configure?.Invoke( w );
		}, v => { v.ReplaceHands = false; v.FieldOfView = 54; configureView?.Invoke( v ); } );

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
	[
		.. Define<Tf2Melee>( "bat", "Bat", "models/weapons/w_models/w_bat.mdl", "models/weapons/v_models/v_bat_scout.mdl", "Weapon_Bat", 35, 0.5f ),
		.. Define<Tf2Melee>( "shovel", "Shovel", "models/weapons/w_models/w_shovel.mdl", "models/weapons/v_models/v_shovel_soldier.mdl", "Weapon_Shovel", 65, 0.8f ),
		.. Define<Tf2Melee>( "fireaxe", "Fire Axe", "models/weapons/w_models/w_fireaxe.mdl", "models/weapons/v_models/v_fireaxe_pyro.mdl", "Weapon_FireAxe", 65, 0.8f ),
		.. Define<Tf2Melee>( "bottle", "Bottle", "models/weapons/w_models/w_bottle.mdl", "models/weapons/v_models/v_bottle_demoman.mdl", "Weapon_Bottle", 65, 0.8f ),
		.. Define<Tf2Melee>( "fists", "Fists", null, "models/weapons/c_models/c_heavy_arms.mdl", "Weapon_Fist", 65, 0.8f, configure: w => w.Punches = true,
			configureView: v => v.ActivityPrefix = "ACT_FISTS_VM_" ),
		.. Define<Tf2Melee>( "bonesaw", "Bonesaw", "models/weapons/w_models/w_bonesaw.mdl", "models/weapons/v_models/v_bonesaw_medic.mdl", "Weapon_Bonesaw", 65, 0.8f ),
	];
}

/// <summary>
/// The Spy's Knife: 40 damage, no random crits, and an instant stab. From behind it is a backstab: a crit for twice the
/// victim's health (TF2 wiki). The knife raises when a backstab is lined up.
/// </summary>
[Title( "Knife" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Knife : Tf2Melee
{
	GameObject _victim;
	bool _ready;
	TimeUntil _raised;

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() =>
		Define<Tf2Knife>( "knife", "Knife", "models/weapons/w_models/w_knife.mdl", "models/weapons/v_models/v_knife_spy.mdl", "Weapon_Knife", 40, 0.8f, 0,
			configureView: v => v.AdditionalActivityPrefix = "ACT_BACKSTAB_VM_" );

	protected override Tf2Crit RollCrit() => Tf2Damage.Boost( AimIgnoreRoot );

	protected override void OnSwingStart()
	{
		_victim = BackstabTarget();
		_ready = false;
	}

	protected override string SwingClip( bool right ) => _victim.IsValid() ? FindClip( "ACT_VM_SWINGHARD" ) : FindClip( "ACT_VM_HITCENTER" );

	protected override float HitDamage( SceneTraceResult tr, ref Tf2Crit crit )
	{
		if ( _victim.IsValid() && tr.GameObject.IsValid() && RootOf( tr.GameObject ) == _victim )
		{
			// A Razorback takes the stab and leaves the Spy unable to attack for a moment.
			if ( Tf2SniperWearable.WornBy<Tf2Razorback>( _victim ) is { Ready: true } shield )
			{
				shield.Break();
				SetNextPrimaryFire( Tf2Razorback.SpyStun );
				crit = Tf2Crit.None;
				_victim = null;
				return 0;
			}
			crit = Tf2Crit.Full;
			// Twice the victim's health, so that nothing short of invulnerability survives it.
			return HealthOf( _victim ) * 2;
		}
		return base.HitDamage( tr, ref crit );
	}

	protected override void OnHit( SceneTraceResult tr, float damage )
	{
		if ( !_victim.IsValid() ) return;
		_victim = null;
	}

	static float HealthOf( GameObject target ) => MathF.Max( Npcs.HealthOf( target )?.Health ?? 150, 1 );

	static GameObject RootOf( GameObject hit ) =>
		hit.GetComponentInParent<PlayerController>()?.GameObject ?? (Npcs.HealthOf( hit ) as Component)?.GameObject ?? hit;

	/// <summary>The enemy the swing trace hits, if the Spy is behind and facing them.</summary>
	GameObject BackstabTarget()
	{
		var tr = SwingTrace();
		if ( !tr.Hit || !IsFlesh( tr.GameObject ) || IsFriendly( tr.GameObject ) ) return null;
		var root = RootOf( tr.GameObject );
		return IsBehindAndFacing( root ) ? root : null;
	}

	/// <summary>
	/// The TF2 wiki's three backstab checks, flat on the ground: the victim faces away from the Spy, the Spy aims within
	/// about 60 degrees of the victim, and the Spy's aim is within about 107 degrees of the victim's facing.
	/// </summary>
	bool IsBehindAndFacing( GameObject target )
	{
		var owner = Owner;
		if ( !owner.IsValid() ) return false;
		var toTarget = (target.WorldPosition - owner.WorldPosition).WithZ( 0 ).Normal;
		var ownerForward = AimRay.Forward.WithZ( 0 ).Normal;
		var targetForward = (target.GetComponent<PlayerController>() is { } player ? player.EyeAngles.Forward : target.WorldRotation.Forward).WithZ( 0 ).Normal;
		return toTarget.Dot( targetForward ) > 0 && toTarget.Dot( ownerForward ) > 0.5f && targetForward.Dot( ownerForward ) > -0.3f;
	}

	/// <summary>TF2 raises the knife (ACT_BACKSTAB_VM_UP) while a backstab is lined up and lowers it when it isn't.</summary>
	protected override void UpdateOwner()
	{
		if ( WeaponModel is not SourceViewModel view || !NextPrimaryFireReady() ) return;
		var ready = BackstabTarget().IsValid();
		if ( ready != _ready )
		{
			_ready = ready;
			var clip = FindClip( ready ? "ACT_BACKSTAB_VM_UP" : "ACT_BACKSTAB_VM_DOWN" );
			if ( clip is not null ) view.PlayMeleeSwing( clip );
			_raised = ready && clip is not null && Renderer( view ) is { } model && model.AnimationClips().TryGetValue( clip, out var up ) ? up.Duration : 0;
		}
		else if ( _ready && _raised && FindClip( "ACT_BACKSTAB_VM_IDLE" ) is { } idle )
		{
			_raised = 1e6f;
			view.PlaySequence( idle );
		}
	}

	static Model Renderer( SourceViewModel view ) => view.Renderer?.Model;
	bool NextPrimaryFireReady() => CanPrimaryAttack();
}

/// <summary>The Kukri, the Sniper's stock melee: 65 damage on the Sniper's own arms.</summary>
[Title( "Kukri" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Kukri : Tf2Melee
{
	const string Model = "models/weapons/c_models/c_machete/c_machete.mdl";

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() =>
		Define<Tf2Kukri>( "kukri", "Kukri", Model, "models/weapons/c_models/c_sniper_arms.mdl", "Weapon_Machete", 65, 0.8f,
			configureView: Tf2CModel.View( "ACT_MELEE_VM_", Model ) );
}
