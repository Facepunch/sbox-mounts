using System;
using Source1.Portals;
using Shot = Sandbox.BaseCombatWeapon.ShotEffect;

namespace Source1.Portal;

public sealed partial class Sentry
{
	Mode? _shown;
	Angles _pose;
	SoundHandle _voice;
	TimeUntil _nextBurst, _nextPing, _nextTalk;
	readonly TurretLaser _laser = new();
	SpriteRenderer _eye;
	readonly List<GameObject> _wires = [];

	void Animate( Transform eye )
	{
		if ( _shown != State )
		{
			_animation.Play( State switch
			{
				Mode.Deploy => "deploy",
				Mode.Retire or Mode.Shutdown => "retract",
				Mode.Disabled when Renderer.Model.AnimationClips().ContainsKey( "idle_eye_off" ) => "idle_eye_off",
				Mode.Disabled or Mode.Idle => "idle",
				_ => "idlealert"
			} );
			if ( !Application.IsDedicatedServer ) ShowState();
			_shown = State;
		}
		else if ( _animation.Current is "fire" or "fire2" && _animation.Finished )
			_animation.Play( "idlealert" );

		// The pose parameters aren't angles in world space. Steer by the actual sight error.
		var error = (Aim - (WorldRotation.Inverse * eye.Rotation).Angles()).Normal;
		var step = Math.Min( 360 * Time.Delta, 18 );
		var gain = Math.Min( Time.Delta / 0.075f, 1f / 3 );
		float Adjust( SourceModelPoseLayerData axis, float value, float delta )
		{
			if ( axis?.Positions is not { Length: >= 2 } limits ) return 0;
			var pose = Math.Clamp( value + Math.Clamp( delta * gain, -step, step ), limits[0], limits[^1] );
			_animation.SetPoseParameter( axis.Parameter, pose );
			return pose;
		}
		_pose.pitch = Adjust( _pitch, _pose.pitch, error.pitch );
		_pose.yaw = Adjust( _yaw, _pose.yaw, error.yaw );
		_animation.Tick();

		if ( !Application.IsDedicatedServer && State == Mode.Search && _nextPing <= 0 )
		{
			Play( "Ping" );
			_nextPing = 1;
		}
	}

	void ShowState()
	{
		var extended = State is Mode.Deploy or Mode.Search or Mode.Track or Mode.Held or Mode.Tipping;
		if ( extended && _wires.Count == 0 ) AddWires();
		foreach ( var wire in _wires ) wire.Enabled = extended;
		// Portal's second skin is inactive. Portal 2 uses that slot for the defective casing.
		if ( _mount == "portal" && (State == Mode.Disabled || _shown == Mode.Disabled) )
			Renderer.MaterialGroup = Renderer.Model.GetMaterialGroupName( State == Mode.Disabled ? 1 : 0 );

		if ( _shown is null ) return;
		switch ( State )
		{
			case Mode.Deploy: Play( "Deploy" ); Say( "TalkDeploy" ); break;
			case Mode.Track: Play( "Activate" ); break;
			case Mode.Search when _nextTalk <= 0: Say( "TalkSearch" ); break;
			case Mode.Retire: Play( "Retire" ); Say( "TalkRetire" ); break;
			case Mode.Held: Say( "TalkPickup" ); break;
			case Mode.Tipping: Say( "TalkTipped" ); break;
			case Mode.Shutdown: Play( "Die" ); Play( "Retract" ); Say( "TalkDisabled" ); break;
		}
	}

	SoundHandle Play( string cue ) => Sounds.Sound( $"NPC_FloorTurret.{cue}", _mount ) is { } sound ? GameObject.PlaySound( sound ) : null;

	void Say( string cue )
	{
		_voice?.Stop();
		_voice = Play( cue );
		_nextTalk = 1.75f;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Complain()
	{
		if ( !Application.IsDedicatedServer && _voice is not { IsPlaying: true } ) Say( "TalkShotAt" );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void DryFire()
	{
		if ( Application.IsDedicatedServer ) return;
		Play( "DryFire" );
		Play( "Activate" );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentVolley( int pair, Shot left, Shot right, byte leftCrossings, byte rightCrossings )
	{
		if ( !_animation.IsReady ) return;
		_animation.Play( pair == 0 ? "fire" : "fire2", restart: true );
		if ( Application.IsDedicatedServer ) return;
		if ( State == Mode.Track && _nextTalk <= 0 )
		{
			Say( "TalkActive" );
			_nextTalk = 2.5f;
		}
		if ( _nextBurst <= 0 )
		{
			Play( "ShotSounds" );
			// Portal 2's ShotSounds contains a four-shot burst with a scripted block_entries interval.
			if ( _mount == "portal2" ) _nextBurst = Game.Random.Float( 0.19f, 0.27f );
		}
		ShowShot( pair, left, leftCrossings );
		ShowShot( pair + 1, right, rightCrossings );
	}

	void ShowShot( int barrel, Shot shot, byte crossings )
	{
		if ( shot.Origin is not { } start ) return;
		var attachment = Renderer.GetAttachmentObject( Barrels[barrel] );
		WeaponEffects.MuzzleFlash( "PISTOL", attachment, false, _mount );
		var muzzle = attachment?.WorldPosition ?? start;
		if ( crossings > 0 && Scene.Get<PortalSurface>() is { } path )
			path.DrawTrace( muzzle, start, shot.HitPosition, 0, DrawTracer, crossings );
		else DrawTracer( muzzle, shot.HitPosition );
		if ( shot.Hit ) BaseCombatWeapon.ImpactEffect( shot, (shot.HitPosition - start).Normal );

		void DrawTracer( Vector3 from, Vector3 to ) => WeaponEffects.DrawTracer( Scene, "PISTOL", from, to, _mount );
	}

	void AddWires()
	{
		for ( int i = 1; i <= 4; i++ )
		{
			var start = Renderer.GetAttachmentObject( $"Wire{i}_start" );
			var end = Renderer.GetAttachmentObject( $"Wire{i}_end" );
			if ( !start.IsValid() || !end.IsValid() ) continue;
			var wire = new GameObject( start, false, "Cable" );
			wire.NetworkMode = NetworkMode.Never;
			var line = wire.AddComponent<LineRenderer>();
			line.Width = 0.7f;
			line.Color = Color.Black;
			var rope = wire.AddComponent<VerletRope>();
			rope.LinkedRenderer = line;
			rope.Attachment = end;
			rope.Slack = 9;
			_wires.Add( wire );
		}
	}

	protected override void OnPreRender()
	{
		if ( !Renderer.IsValid() || Renderer.GetAttachment( "eyes" ) is not { } eye ) return;
		if ( !_eye.IsValid() && Renderer.GetAttachmentObject( "light" ) is { } light )
			_eye = MountedEffects.AddSprite( light, "sprites/glow1", _mount );
		bool off = State is Mode.Disabled or Mode.Shutdown;
		var (scale, brightness) = State switch
		{
			Mode.Track or Mode.Tipping => (0.4f, 255),
			Mode.Search when _nextPing > 0.5f => (0.3f, 224),
			_ => (0.2f, 192)
		};
		MountedEffects.SetSprite( _eye, scale, off ? 0 : brightness, Color.Red );
		_laser.Draw( GameObject, _mount, new Ray( eye.Position, eye.Rotation.Forward ), Range, Color.Red, !off );
	}

	protected override void OnDisabled()
	{
		_voice?.Stop();
		_laser.Hide();
		if ( _eye.IsValid() ) _eye.Enabled = false;
	}
}
