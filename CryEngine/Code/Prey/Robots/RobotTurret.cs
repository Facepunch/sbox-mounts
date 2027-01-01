using System;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace Prey;

/// <summary>
/// A turret, which can be carried and put down anywhere. It opens up as it sees something hostile, turns to it and fires.
/// Knocked over it's no good until someone stands it up again.
/// </summary>
[Title( "Turret" ), Category( "Prey" ), Icon( "security" )]
public sealed class RobotTurret : Robot
{
	/// <summary>Bullets a second, how hard each hits, and from how near to how far it goes from always to never hitting. As in the game.</summary>
	const float Rate = 6, Harm = 5, Surely = 8, Never = 35;

	/// <summary>How quickly it turns, in degrees a second.</summary>
	const float YawSpeed = 200, PitchSpeed = 150;

	/// <summary>Seconds that it still minds someone it has lost sight of, and that it looks for them.</summary>
	const float Remembers = 1.75f, Looks = 9;

	/// <summary>Someone has switched it off.</summary>
	[Sync( SyncFlags.FromHost )] public bool Off { get; private set; }

	/// <summary>It stands up, ready to fire.</summary>
	[Sync( SyncFlags.FromHost )] public bool Open { get; private set; }

	/// <summary>It lies on its side.</summary>
	[Sync( SyncFlags.FromHost )] public bool Fallen { get; private set; }

	/// <summary>What's to be hit of it once it stands up.</summary>
	[Property] public BoxCollider Head { get; set; }

	/// <summary>Where it's turned to, in degrees from straight ahead.</summary>
	[Sync( SyncFlags.FromHost )] public float Yaw { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Pitch { get; private set; }

	internal override float StunLasts => 15;
	internal override Vector3 Middle => WorldPosition + WorldRotation.Up * (Open ? 0.75f : 0.35f) * Space.Metre;

	/// <summary>It barely moves, and gives off sparks.</summary>
	internal bool Broken => Stage >= RobotStage.Disabled;
	bool Able => !Off && !Fallen && !Broken && !Stunned && !dying;

	Rigidbody body;
	GameObject foe;
	TimeSince sinceSeen = 100, sinceOpened, sinceToppled, sinceUpright, sinceFell, sinceDropped = 100;
	TimeUntil nextLook, nextShot, nextSearch;
	bool wakeBody, flails, toldLost;

	// Everything it does is a matter of where it's turned to
	protected override BaseSchedule SelectSchedule() => GetSchedule<RobotRestSchedule>();

	protected override void OnStart()
	{
		base.OnStart();
		body = GetComponent<Rigidbody>();
	}

	protected override void OnCarryStarted( GameObject carrier )
	{
		base.OnCarryStarted( carrier );
		Say( Bark.Carried );
	}

	protected override void OnCarryStopped( GameObject carrier )
	{
		base.OnCarryStopped( carrier );
		// The engine holds an NPC still once it's let go of
		wakeBody = true;
		sinceDropped = 0;
	}

	private protected override void Decide( float delta )
	{
		if ( wakeBody && body.IsValid() )
		{
			wakeBody = false;
			body.MotionEnabled = true;
		}
		Balance();

		if ( nextLook )
		{
			nextLook = 0.1f;
			foe = Able ? Aimable( FindTarget( Remembers ) ) : null;
			if ( foe.IsValid() && Sees( foe ) )
				sinceSeen = 0;
		}

		if ( !Able )
		{
			Firing = false;
			Mood = TyphonMood.Idle;
			if ( Open && !Broken && !(Fallen && flails) )
				Fold();
			if ( Fallen )
				Flail( delta );
			return;
		}

		if ( foe.IsValid() )
		{
			Mood = TyphonMood.Combat;
			toldLost = false;
			if ( !Open )
				Unfold( true );
			else if ( current?.Name == "search" )
				Do( null );
			if ( sinceOpened > 0.7f )
				Track( foe, delta );
			return;
		}

		Firing = false;
		if ( !Open )
		{
			Mood = TyphonMood.Idle;
			Chatter();
			return;
		}
		Mood = sinceSeen < Looks ? TyphonMood.Search : TyphonMood.Idle;
		if ( sinceSeen > Remembers && !toldLost )
		{
			toldLost = true;
			nextSearch = Game.Random.Float( 0.5f, 1.5f );
			_ = Say( Bark.Lost ) || Say( Bark.Search );
		}
		if ( sinceSeen > Looks )
		{
			Fold();
			return;
		}
		Yaw = Toward( Yaw, 0, YawSpeed * 0.15f * delta );
		Pitch = Toward( Pitch, 0, PitchSpeed * 0.15f * delta );
		if ( toldLost && nextSearch && Action is null )
			Do( Kind.Find( "search" ) );
	}

	TimeUntil nextWord = Game.Random.Float( 4, 20 );

	/// <summary>It says something now and then, and to someone who comes up to it.</summary>
	void Chatter()
	{
		if ( !nextWord )
			return;
		nextWord = 1;
		bool company = Faction == Factions.Ally && Scene.GetAllComponents<PlayerController>().Any( x => DistanceTo( x.GameObject ) < 3.2f && Sees( x.GameObject ) );
		if ( company && Say( Bark.Approach ) || Say( Bark.Wander ) )
			nextWord = Game.Random.Float( 12, 35 );
	}

	/// <summary>Only what's ahead of it, and not too far above or below.</summary>
	GameObject Aimable( GameObject target )
	{
		if ( !target.IsValid() || DistanceTo( target ) > Never )
			return null;
		var (yaw, _) = AnglesTo( Typhon.MiddleOf( target ) );
		return MathF.Abs( yaw ) < 95 ? target : null;
	}

	void Unfold( bool notice )
	{
		Open = true;
		sinceOpened = 0;
		Do( Kind.Find( "open" ) );
		if ( notice )
			Say( Bark.Notice );
	}

	void Fold()
	{
		Open = false;
		Yaw = Pitch = 0;
		Do( Kind.Find( "close" ) );
	}

	(float Yaw, float Pitch) AnglesTo( Vector3 at )
	{
		var to = WorldTransform.PointToLocal( at ) - Vector3.Up * 1.1f * Space.Metre;
		return (MathX.RadianToDegree( MathF.Atan2( to.y, to.x ) ), MathX.RadianToDegree( MathF.Atan2( to.z, to.WithZ( 0 ).Length ) ));
	}

	static float Toward( float from, float to, float step ) => from < to ? MathF.Min( from + step, to ) : MathF.Max( from - step, to );

	/// <summary>Turns to someone, and fires for as long as they're before its barrels.</summary>
	void Track( GameObject target, float delta )
	{
		var at = Typhon.MiddleOf( target );
		var (yaw, pitch) = AnglesTo( at );
		(yaw, pitch) = (Math.Clamp( yaw, -90, 90 ), Math.Clamp( pitch, -25, 60 ));
		Yaw = Toward( Yaw, yaw, YawSpeed * delta );
		Pitch = Toward( Pitch, pitch, PitchSpeed * delta );
		Firing = sinceSeen < 0.3f && Action is null && MathF.Abs( Yaw - yaw ) < 7 && MathF.Abs( Pitch - pitch ) < 7;
		if ( !Firing || !nextShot )
			return;
		nextShot = 1 / Rate;
		Say( Bark.Taunt );

		// Whether it hits is a matter of how far they are, and one that isn't its own master can't aim
		var from = Muzzle;
		float far = at.Distance( from ) / Space.Metre;
		float chance = Math.Clamp( 1 - (far - Surely) / (Never - Surely), 0, 1 );
		if ( Master.IsValid() )
			chance = MathF.Min( chance, 0.3f );
		var way = (at + Typhon.VelocityOf( target ) * 0.04f - from).Normal;
		Fire( from, Game.Random.Float() < chance ? Spread( way, 0.8f ) : Spread( way, Game.Random.Float( 3, Master.IsValid() ? 20 : 9 ) ) );
	}

	Vector3 Muzzle => BonePosition( "muzzle_jnt" );

	static Vector3 Spread( Vector3 way, float degrees )
	{
		var aside = Rotation.LookAt( way );
		float around = Game.Random.Float( 0, MathF.Tau ), off = MathF.Tan( MathX.DegreeToRadian( degrees ) );
		return (way + (aside.Left * MathF.Cos( around ) + aside.Up * MathF.Sin( around )) * off).Normal;
	}

	void Fire( Vector3 from, Vector3 way )
	{
		var hit = Scene.Trace.Ray( from, from + way * 60 * Space.Metre ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).UseHitboxes().Run();
		var victim = hit.Hit ? WholeOf( hit.GameObject ) : null;
		Shot( hit.EndPosition, hit.Hit ? hit.Normal : 0 );
		EmitStimulus( "gunshot", 1500 );
		if ( victim is null || !Harms( victim ) && !flails )
			return;
		Hurt( victim, Harm, way, "bullet" );
		if ( victim.GetComponent<Rigidbody>() is { } loose && victim.GetComponent<BaseNpc>() is null && !loose.IsProxy )
			loose.ApplyImpulseAt( hit.EndPosition, way * 60 * MathF.Min( loose.Mass, 50 ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void Shot( Vector3 at, Vector3 normal )
	{
		if ( !Ready || Application.IsDedicatedServer )
			return;
		if ( Effects.IsValid() )
		{
			Effects.ShowAt( RobotDress.MuzzleFlash, "muzzle", 0, 0.1f );
			Effects.ShowAt( RobotDress.Shell, "shelleject", 0, 0.1f );
		}
		RobotEffects.Tracer( Scene, Muzzle, at, normal, Effects.IsValid() );
		GetComponent<RobotSounds>()?.Shot( at );
		// Only on this machine: it isn't a move of its own
		if ( current is null )
			animator.Play( Kind.Find( "recoil" ) );
	}

	// ---- Upright or not

	void Balance()
	{
		float up = WorldRotation.Up.z;
		bool held = PhysicsCarrier.IsValid();
		if ( held || up > 0.6f )
			sinceToppled = 0;
		if ( up < 0.8f )
			sinceUpright = 0;

		if ( !Fallen && sinceToppled > 0.35f )
		{
			Fallen = true;
			flails = !Off && !Broken && !Stunned;
			sinceFell = 0;
			if ( flails )
				Say( Bark.Fallen, true );
		}
		else if ( Fallen && !held && sinceUpright > 0.6f )
		{
			Fallen = flails = false;
			if ( !Off && !Broken )
				Say( Bark.Deploy );
		}
	}

	bool floats;

	/// <summary>One that a Technopath brings along was never anyone else's.</summary>
	internal void TakeAtOnce( Typhon master )
	{
		Master = master;
		TakeSide();
	}

	/// <summary>A Technopath has it hang in the air beside it, and lets it drop when it can't any more.</summary>
	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || !body.IsValid() )
			return;
		var place = !dying && !PhysicsCarrier.IsValid() && Master.IsValid() ? Master.PlaceOf( this ) : null;
		if ( place is not { } at )
		{
			if ( floats )
			{
				floats = false;
				body.Gravity = true;
			}
			return;
		}
		if ( !floats )
		{
			floats = true;
			body.Gravity = false;
			body.MotionEnabled = true;
		}
		body.Velocity = ((at.Position - WorldPosition) * 5).ClampLength( 9 * Space.Metre );
		var turn = (at.Rotation * WorldRotation.Inverse).Normal;
		if ( turn.w < 0 )
			turn = new Rotation( -turn.x, -turn.y, -turn.z, -turn.w );
		body.AngularVelocity = new Vector3( turn.x, turn.y, turn.z ) * 2 * 7;
	}

	/// <summary>Fires about itself for a moment before it gives up.</summary>
	void Flail( float delta )
	{
		if ( !flails )
			return;
		if ( Stunned || Broken || sinceFell > 2.6f )
		{
			flails = false;
			Say( Bark.FallenDone );
			Fold();
			return;
		}
		if ( !Open )
			Unfold( false );
		Yaw = 70 * MathF.Sin( sinceFell * 9 );
		Pitch = 15 + 30 * MathF.Sin( sinceFell * 13 );
		if ( !nextShot || Action is not null )
			return;
		nextShot = 1 / Rate;
		if ( Renderer.TryGetBoneTransform( "gunBase_jnt", out var gun ) && (Muzzle - gun.Position).Normal is { Length: > 0.5f } way )
			Fire( Muzzle, Spread( way, 6 ) );
	}

	// ---- Being used

	private protected override IPressable.Tooltip? Offer( GameObject player )
	{
		if ( Fallen )
			return new IPressable.Tooltip( "Stand it up", "north", Kind.Title );
		if ( Broken )
			return new IPressable.Tooltip( "Repair", "build", Kind.Title );
		if ( Faction != Factions.Ally )
			return new IPressable.Tooltip( Stunned || Master is null ? "Hack" : "Can't hack it: a Technopath has it", "terminal", "Has it fight on your side" );
		return new IPressable.Tooltip( Off ? "Switch on" : "Switch off", "power_settings_new", Kind.Title );
	}

	private protected override void Use( GameObject player )
	{
		if ( Fallen )
		{
			WorldRotation = Rotation.FromYaw( WorldRotation.Up.z > -0.3f && WorldRotation.Forward.WithZ( 0 ).Length > 0.2f ? WorldRotation.Yaw() : (WorldPosition - player.WorldPosition).EulerAngles.yaw );
			WorldPosition += Vector3.Up * 14;
			if ( body.IsValid() )
			{
				body.MotionEnabled = true;
				body.Velocity = body.AngularVelocity = 0;
			}
			return;
		}
		if ( Broken )
		{
			Mend();
			if ( Open )
				Fold();
			return;
		}
		if ( Faction != Factions.Ally )
		{
			if ( Master.IsValid() )
				return;
			Hacked = true;
			Forget();
			foe = null;
			TakeSide();
			Say( Bark.Deploy, true );
			return;
		}
		Off = !Off;
		Forget();
		foe = null;
		Say( Off ? Bark.Carried : Bark.Deploy, true );
	}

	private protected override RobotLens LensNow() => Off || Broken || Stunned || Fallen && !flails ? RobotLens.None : base.LensNow();

	// ---- What's done to it

	private protected override void OnHurt( float damage, GameObject by )
	{
		// Someone it can't turn to yet: it has a look
		if ( Able && !Open && by.IsValid() && GetDisposition( by ) == Disposition.Hostile )
		{
			sinceSeen = 0;
			Unfold( false );
		}
	}

	private protected override void OnStun()
	{
		Firing = false;
		foe = null;
	}

	internal override void Shove( Vector3 velocity )
	{
		if ( !body.IsValid() || !body.MotionEnabled )
			return;
		body.Velocity += velocity * 0.6f;
		body.AngularVelocity += velocity.Cross( Vector3.Down ) * 0.012f;
	}

	protected override bool BeginDeathSequence( IDamageable.DeathEvent death )
	{
		dying = gone = true;
		Firing = false;
		if ( !Ready )
			return false;
		Cry( true );
		GoOff( 3, 2.5f, 3, "Play_Turret_Destroyed" );
		return false;
	}

	// ---- How it looks

	float yaw, pitch, aiming;

	private protected override void Show( float delta )
	{
		if ( Head.IsValid() && Head.Enabled != Open )
			Head.Enabled = Open;
		animator.Mood = Broken && Stage != RobotStage.Wrecked || Stunned && Open ? RobotRigs.Slumped : Open ? RobotRigs.Open : -1;
		if ( current is null && animator.Finished && animator.Move is not null )
			animator.Play( null );
		animator.Update( delta, 0 );

		// Between what the host says ten times a second or more
		yaw = MathX.Lerp( yaw, Yaw, Math.Clamp( delta * 18, 0, 1 ) );
		pitch = MathX.Lerp( pitch, Pitch, Math.Clamp( delta * 18, 0, 1 ) );
		aiming = Toward( aiming, Open && animator.Mood == RobotRigs.Open && current is null && sinceShown > 0.2f ? 1 : 0, delta * 4 );
		if ( current is not null )
			sinceShown = 0;
		var parameters = Renderer.Animation.Parameters;
		foreach ( var aim in Kind.Rig.Aims )
			parameters.TrySet( aim.Clip, Math.Clamp( ((aim.Clip == RobotRigs.Yaw ? yaw : -pitch) - aim.Least) / (aim.Most - aim.Least), 0, 1 ) );
		parameters.TrySet( "aiming", aiming );
	}

	TimeSince sinceShown = 10;
}
