using System;
using Sandbox.Npcs;

namespace Respawn.R5;

/// <summary>
/// Apex wildlife leaping/pounce strike behaviour (ACT_MELEE_CHARGE, then ACT_MELEE_CHARGE_HIT or _MISS).
/// </summary>
[Title( "Apex Strike" )]
[Category( "Respawn" )]
public sealed class ApexStrike : CreatureBehaviour
{
	static readonly string[] HitEvents = ["AE_MELEE_HIT", "AE_NPC_CHARGE_HIT", "AE_RADIUS_DAMAGE_DEF", "AE_NPC_RADIUS_HIT"];

	[Property] public string Activity { get; set; } = "ACT_MELEE_CHARGE";
	[Property] public string HitActivity { get; set; }
	[Property] public string MissActivity { get; set; }
	[Property] public float MinRange { get; set; }
	[Property] public float MaxRange { get; set; } = 240;
	[Property] public float Interval { get; set; } = 3;
	[Property] public float Damage { get; set; } = 25;
	[Property] public float Radius { get; set; } = 60;
	[Property] public bool AllRound { get; set; }
	[Property] public bool Travels { get; set; } = true;
	[Property] public float Knockback { get; set; } = 400;

	[Sync( SyncFlags.FromHost )] string Playing { get; set; }
	public override string Animation => Playing;
	public override bool AllowsRun => true;

	string _clip, _hit, _miss;
	float _hitTime;
	bool _struck;
	TimeSince _started;
	TimeSince _last = 10;
	Transform _anchor;

	protected override void OnConfigure( Model model, ModelSequences sequences )
	{
		_clip = sequences.FindActivity( Activity );
		_hit = HitActivity is null ? null : sequences.FindActivity( HitActivity );
		_miss = MissActivity is null ? null : sequences.FindActivity( MissActivity );
		var cue = sequences.Get( _clip )?.Events.FirstOrDefault( e => HitEvents.Contains( e.Name ) );
		_hitTime = (cue?.Cycle ?? 0.5f) * Duration( _clip, 1 );
	}

	public override IEnumerable<(string Name, bool Loop)> AnimationChoices =>
		new[] { _clip, _hit, _miss }.Where( x => x is not null ).Select( x => (x, false) );

	public override bool Think( GameObject target )
	{
		var npc = Npc;
		if ( !npc.IsValid() || _clip is null )
			return false;
		if ( Playing is not null )
			return Continue();
		if ( !target.IsValid() || _last < Interval || npc.IsAirborne )
			return false;

		var to = (target.WorldPosition - WorldPosition).WithZ( 0 );
		var distance = to.Length;
		if ( distance < MinRange || distance > MaxRange || !AllRound && to.Normal.Dot( WorldRotation.Forward.WithZ( 0 ).Normal ) < 0.5f )
			return false;
		var eye = WorldPosition + Vector3.Up * npc.EyeHeight;
		if ( Scene.Trace.Ray( eye, target.GetBounds().Center ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "npc", "player", "trigger", "ragdoll" ).Run().Hit )
			return false;

		npc.Movement?.Stop();
		WorldRotation = Rotation.LookAt( to );
		Begin( _clip );
		_struck = false;
		return true;
	}

	void Begin( string clip )
	{
		Playing = clip;
		_started = 0;
		_anchor = WorldTransform;
	}

	bool Continue()
	{
		if ( Travels )
			Travel();
		if ( Playing == _clip && !_struck && _started >= _hitTime )
		{
			_struck = true;
			var landed = Hit();
			if ( (landed ? _hit : _miss) is { } next )
			{
				Begin( next );
				return true;
			}
		}
		if ( _started < Duration( Playing, 1 ) )
			return true;
		Playing = null;
		_last = 0;
		return false;
	}

	bool Hit()
	{
		var npc = Npc;
		var center = WorldPosition + (AllRound ? Vector3.Zero : WorldRotation.Forward * Radius * 0.5f) + Vector3.Up * 40;
		var landed = false;
		foreach ( var victim in Scene.FindInPhysics( new Sphere( center, Radius ) ).Select( x => x.Root ).Distinct() )
		{
			if ( victim == GameObject.Root || victim.GetComponentInChildren<Component.IDamageable>() is null
				|| npc.GetDisposition( victim ) != Disposition.Hostile )
				continue;
			npc.Damage( victim, WorldPosition, victim.GetBounds().Center, "melee", Damage );
			if ( Respawn.Npcs.IsPlayer( victim ) && Knockback > 0 )
				CreatureNpc.KnockbackPlayer( victim, ((victim.WorldPosition - WorldPosition).WithZ( 0 ).Normal + Vector3.Up * 0.5f) * Knockback );
			landed = true;
		}
		return landed;
	}

	void Travel()
	{
		if ( ModelSequences.Of( ConfiguredModel ).Get( Playing ) is not { } sequence || Duration( Playing, 0 ) <= 0 )
			return;
		var cycle = Math.Clamp( _started / Duration( Playing, 1 ), 0, 1 );
		var position = sequence.Movement * cycle;
		if ( sequence.MovementPath is { Length: > 1 } path )
		{
			var at = cycle * (path.Length - 1);
			var index = Math.Min( (int)at, path.Length - 2 );
			position = Vector3.Lerp( path[index], path[index + 1], at - index );
		}
		var target = _anchor.PointToWorld( position.WithZ( 0 ) ).WithZ( WorldPosition.z );
		var tr = Scene.Trace.Ray( WorldPosition + Vector3.Up * 24, target + Vector3.Up * 24 ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "npc", "player", "trigger", "ragdoll" ).Run();
		if ( !tr.Hit )
			WorldPosition = target;
	}
}

/// <summary>
/// Plays an authored Respawn death sequence on an NPC corpse before handing off to ragdoll physics.
/// </summary>
[Title( "Apex Death Animation" )]
[Category( "Respawn" )]
public sealed class ApexDeathAnimation : Component, Component.IDamageable.IEvents
{
	const float RunningSpeed = 120;

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent e )
	{
		if ( e.Victim != GameObject || !e.Ragdoll.IsValid() || e.Ragdoll.GetComponent<SkinnedModelRenderer>() is not { Model: { } model } )
			return;
		var tags = e.DamageInfo?.Tags;
		if ( tags is not null && (tags.Contains( DamageTags.Explosion ) || tags.Contains( DamageTags.Crush )) )
			return;

		var sequences = ModelSequences.Of( model );
		var speed = GetComponent<BaseNpc>()?.Animation?.MoveVelocity.WithZ( 0 ).Length ?? 0;
		var from = (e.DamageInfo?.Origin ?? WorldPosition) - WorldPosition;
		var fromFront = from.WithZ( 0 ).Normal.Dot( WorldRotation.Forward.WithZ( 0 ).Normal ) >= 0;
		string Pick( string activity )
		{
			var choices = sequences.All.Where( x => !x.Delta && x.Activity == activity && x.ActivityModifiers is not { Length: > 0 }
				&& model.AnimationClips().ContainsKey( x.Name ) ).ToArray();
			var roll = Game.Random.Float( 0, choices.Sum( x => Math.Max( x.ActivityWeight, 1 ) ) );
			foreach ( var choice in choices )
				if ( (roll -= Math.Max( choice.ActivityWeight, 1 )) <= 0 )
					return choice.Name;
			return choices.LastOrDefault()?.Name;
		}
		var clip = (tags?.Contains( DamageTags.Headshot ) == true ? Pick( "ACT_DIE_HEADSHOT" ) : null)
			?? (speed > RunningSpeed ? Pick( "ACT_DIE_RUNNING" ) : null)
			?? Pick( fromFront ? "ACT_DIEFORWARD" : "ACT_DIEBACKWARD" )
			?? Pick( "ACT_DIESIMPLE" );
		if ( clip is null )
			return;
		if ( e.Ragdoll.GetComponent<ModelPhysics>() is { } physics )
			physics.MotionEnabled = false;
		e.Ragdoll.WorldTransform = WorldTransform;
		var pose = e.Ragdoll.AddComponent<ApexDeathPose>();
		pose.Clip = clip;
		pose.Anchor = WorldTransform;
	}
}

[Title( "Apex Death Pose" )]
[Category( "Respawn" )]
public sealed class ApexDeathPose : Component
{
	const float MaxDuration = 6;

	[Property] public string Clip { get; set; }
	[Property] public Transform Anchor { get; set; }

	readonly AnimationPlayer _animation = new();
	ModelPhysics _physics;
	TimeSince _started;
	bool _playing;

	protected override void OnStart()
	{
		_physics = GetComponent<ModelPhysics>();
		if ( _physics.IsValid() )
			_physics.MotionEnabled = false;
		WorldTransform = Anchor;
		_started = 0;
	}

	protected override void OnUpdate()
	{
		if ( !_animation.Ensure( GetComponent<SkinnedModelRenderer>(), [(Clip, false)], Clip ) )
		{
			Release();
			return;
		}
		if ( !_playing )
		{
			_animation.Play( Clip, restart: true );
			_playing = true;
		}
		_animation.Tick();
		Travel();
		if ( _physics.IsValid() && (_animation.Finished || _started > MaxDuration) )
			Release();
	}

	void Travel()
	{
		if ( ModelSequences.Of( GetComponent<SkinnedModelRenderer>().Model ).Get( Clip ) is not { } sequence || _animation.Duration <= 0 )
			return;
		var cycle = Math.Clamp( _animation.Elapsed / _animation.Duration, 0, 1 );
		var (position, yaw) = (sequence.Movement * cycle, 0f);
		if ( sequence.MovementPath is { Length: > 1 } path )
		{
			var at = cycle * (path.Length - 1);
			var index = Math.Min( (int)at, path.Length - 2 );
			position = Vector3.Lerp( path[index], path[index + 1], at - index );
			if ( sequence.MovementYaw is { Length: > 1 } turn )
				yaw = MathX.Lerp( turn[index], turn[index + 1], at - index );
		}
		var target = Anchor.ToWorld( new Transform( position, Rotation.FromYaw( yaw ) ) );
		var tr = Scene.Trace.Ray( WorldPosition + Vector3.Up * 36, target.Position + Vector3.Up * 36 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "ragdoll", "npc", "player", "trigger" ).Run();
		WorldTransform = tr.Hit ? WorldTransform.WithRotation( target.Rotation ) : target;
	}

	void Release()
	{
		if ( _physics.IsValid() )
			_physics.MotionEnabled = true;
		_animation.Dispose();
		Destroy();
	}

	protected override void OnDestroy() => _animation.Dispose();
}

/// <summary>
/// Animates Apex humanoid NPCs from their model's Respawn activity sets using weapon class &amp; hold-type modifiers.
/// </summary>
[Title( "Apex Soldier Animator" )]
[Category( "Respawn" )]
public sealed class ApexSoldierAnimator : NpcAnimator
{
	static readonly string[] Pistols = ["mp_weapon_semipistol", "mp_weapon_autopistol", "mp_weapon_wingman", "mp_weapon_shotgun_pistol"];
	static readonly string[] Rockets = ["mp_weapon_rocket_launcher", "mp_weapon_smr", "mp_weapon_mgl", "mp_weapon_epg", "mp_weapon_arc_launcher"];

	static string WeaponClass( BaseCombatWeapon weapon ) =>
		weapon?.GameObject.PrefabInstanceSource is { Length: > 0 } source ? System.IO.Path.GetFileNameWithoutExtension( source ) : "";

	protected override NpcWeaponLayers ResolveWeaponLayers( Model model, ModelSequences sequences, BaseCombatWeapon weapon, Model worldModel, NpcWeaponLayers legs )
	{
		var weaponClass = WeaponClass( weapon );
		var modifiers = new List<string>();
		if ( weaponClass.Length > 0 )
			modifiers.Add( weaponClass );
		if ( Pistols.Contains( weaponClass, StringComparer.OrdinalIgnoreCase ) )
			modifiers.Add( "pistol" );
		if ( Rockets.Contains( weaponClass, StringComparer.OrdinalIgnoreCase ) )
			modifiers.Add( "rocket" );
		var aimed = modifiers.Append( "ads" ).ToArray();
		string Clip( string activity, IReadOnlyCollection<string> active ) => sequences.FindActivity( activity, active );

		var idle = Clip( "ACT_IDLE", modifiers ) ?? Clip( "ACT_MP_STAND_IDLE", modifiers );
		var walk = Clip( "ACT_WALK", modifiers ) ?? Clip( "ACT_MP_WALK_FORWARD", modifiers );
		var run = Clip( "ACT_RUN", modifiers ) ?? Clip( "ACT_MP_RUN_FORWARD", modifiers );
		var clips = new NpcActivities(
			Idle: idle,
			AngryIdle: Clip( "ACT_IDLE_COMBAT", modifiers ) ?? Clip( "ACT_MP_STAND_IDLE", aimed ) ?? idle,
			Attack: Clip( "ACT_RANGE_ATTACK1", modifiers ),
			Reload: Clip( "ACT_RELOAD", modifiers ),
			Walk: walk,
			WalkAim: Clip( "ACT_WALK_AIM", modifiers ) ?? Clip( "ACT_MP_WALK_FORWARD", aimed ) ?? walk,
			Run: run,
			RunAim: Clip( "ACT_RUN_AIM", modifiers ) ?? Clip( "ACT_MP_RUN_FORWARD", aimed ) ?? run );
		var shot = sequences.FindActivity( "ACT_GESTURE_RANGE_ATTACK1", modifiers, delta: true )
			?? sequences.FindActivity( "ACT_MP_ATTACK_STAND_PRIMARYFIRE", modifiers, delta: true );
		var reload = Clip( "ACT_GESTURE_RELOAD", modifiers ) ?? sequences.FindActivity( "ACT_GESTURE_RELOAD", modifiers, delta: true )
			?? Clip( "ACT_MP_RELOAD_STAND", modifiers );
		string[] shots = shot is null ? [] : [shot];
		return new NpcWeaponLayers( clips )
		{
			Reloads = [reload, reload, reload],
			Shots = [[], shots, shots],
		};
	}
}
