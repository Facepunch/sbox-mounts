using System;

namespace Source1.Bgt;

[Title( "Bloody Good Time Character" )]
public sealed class Character : CreatureNpc
{
	[Sync( SyncFlags.FromHost )] internal TimeUntil SleepUntil { get; private set; }
	[Sync( SyncFlags.FromHost )] internal TimeUntil GluedUntil { get; private set; }
	readonly HashSet<Tazer> _tazers = new();
	internal bool Tazered => _tazers.Count > 0;

	internal void SetTazered( Tazer weapon, bool active )
	{
		if ( !active ) { _tazers.Remove( weapon ); return; }
		if ( !_tazers.Add( weapon ) || !Networking.IsHost ) return;
		EndCurrentSchedule();
		Movement?.Stop();
	}

	internal void Restrain( bool asleep, float duration = 10 )
	{
		if ( asleep ) SleepUntil = System.MathF.Max( SleepUntil, duration );
		else GluedUntil = duration;
		EndCurrentSchedule();
		Movement?.Stop();
	}

	protected override Sandbox.Npcs.Schedules.BaseSchedule SelectSchedule() =>
		SleepUntil > 0 || GluedUntil > 0 || Tazered ? null : base.SelectSchedule();

	internal bool Contestant => Voice is not null and not "Guard";
	private protected override (string Idle, string Walk, string Run) LocomotionClips( ModelSequences sequences )
	{
		Renderer.BodyGroups = Renderer.Model.Parts.DefaultMask;
		if ( Contestant ) return (Idle, Move, "Run_BARE_HANDS");
		return Voice is null ? (Idle, Idle, Idle) : base.LocomotionClips( sequences );
	}

	bool? _hurt;
	TimeUntil _nextPain;
	float _stride;
	bool _left;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || !Contestant || Health <= 0 ) return;
		var hurt = Health < MaxHealth * 0.25f;
		if ( _hurt == hurt ) return;
		_hurt = hurt;
		GetComponent<ActorFace>()?.SetExpression( ScenePath( hurt ? "pain_loop02" : "idle_loop01" ) );
	}

	string ScenePath( string name ) => $"scenes/player/{Voice}/{name}.vcd";

	protected override void PlayPainSound( Component.IDamageable.DamageEvent damage )
	{
		if ( Voice is null || _nextPain > 0 ) return;
		var scene = Contestant ? ScenePath( "pain01" ) : null;
		_nextPain = scene is null ? 0 : (Sandbox.Mounting.Directory.Get( "bgt" ) as SourceGameMount)?.FacialScene( scene )?.Duration ?? 0;
		PlayPain( Voice + (Contestant ? ".Pain" : ".Hit"), scene );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayPain( string name, string scene )
	{
		if ( !Application.IsHeadless && Sounds.Sound( name, "bgt" ) is { } sound )
			SentencePlayer.PlayResponse( this, sound, scene );
	}

	private protected override void PlayLocomotion( AnimationPlayer player, SourceModelSequenceData sequence, string clip, Vector3 velocity, float rate )
	{
		var moving = Contestant && velocity.WithZ( 0 ).Length > GroundMoveThreshold && (clip == Move || clip == "Run_BARE_HANDS");
		if ( moving && sequence?.BlendAxes.Length == 2 )
		{
			var local = WorldRotation.Inverse * velocity.WithZ( 0 );
			var edge = Math.Max( Math.Abs( local.x ), Math.Abs( local.y ) );
			player.SetPoseParameter( "move_x", local.x / edge );
			player.SetPoseParameter( "move_y", -local.y / edge );
		}
		// The center of this 3x3 blend is a standing pose. Each moving cell has its own stride length.
		if ( moving && sequence?.BlendGrid.Length == 9 && sequence.BlendGridSpeeds.Length == 9 )
		{
			var direction = WorldRotation.Inverse * velocity.WithZ( 0 ).Normal;
			var cell = ((int)MathF.Round( direction.x ) + 1) * 3 + 1 - (int)MathF.Round( direction.y );
			var speed = velocity.WithZ( 0 ).Length;
			var ground = sequence.BlendGridSpeeds[cell];
			// Some forward runs animate in place and have no extracted root motion.
			var cycle = player.ClipDuration( sequence.BlendGrid[cell] );
			if ( ground <= 1 ) ground = sequence.BlendGridSpeeds.Max();
			if ( ground > 1 ) rate = Math.Clamp( speed / ground, 0.3f, 2.5f );
			if ( Animation.IsGrounded && cycle > 0 && !Application.IsHeadless )
			{
				_stride += Time.Delta * rate / cycle;
				if ( _stride >= 0.5f )
				{
					_stride %= 0.5f;
					Step( _left = !_left, clip == "Run_BARE_HANDS" );
				}
			}
		}
		else _stride = 0;
		player.Play( clip, rate, blend: true );
	}

	internal void Step( bool left, bool running )
	{
		if ( Application.IsHeadless || !Animation.IsGrounded ) return;
		var hit = Scene.Trace.Ray( WorldPosition + Vector3.Up * 16, WorldPosition + Vector3.Down * 24 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( !hit.Hit ) return;
		var suffix = $"Step{(left ? "Left" : "Right")}.{(running ? "run" : "walk")}";
		var surface = hit.Surface?.ResourceName;
		if ( hit.Surface?.ResourcePath is { } path && Sandbox.Mounting.MountUtility.TryParse( path, out string mount )
			&& surface?.StartsWith( mount + "_", StringComparison.OrdinalIgnoreCase ) == true )
			surface = surface[(mount.Length + 1)..];
		var sound = Voice == "Guard" ? Sounds.Sound( $"Guard.{(running ? "Run" : "")}Footstep{(left ? "Left" : "Right")}", "bgt" )
			: Sounds.Sound( $"{Voice}.{surface}.{suffix}", "bgt" ) ?? Sounds.Sound( $"{Voice}.Default.{suffix}", "bgt" );
		if ( sound is not null ) Sound.Play( sound, hit.EndPosition );
	}
}
