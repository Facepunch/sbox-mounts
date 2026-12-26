using System;
using System.Collections.Generic;
using System.Linq;
using Mgs2Tanker.Formats;
using Sandbox;

namespace Mgs2Tanker;

/// <summary>Runs the script-assigned HZX patrol, suspending route time during an encounter.</summary>
public sealed class Mgs2SoldierPatrol : Component, Component.IDamageable
{
	[Property] public List<Vector3> Points { get; set; } = new();
	[Property] public List<int> Waits { get; set; } = new();
	[Property] public float Hearing { get; set; } = 4000 * Units.Scale;
	[Property] public List<int> Actions { get; set; } = new();
	[Property] public List<Vector3> LookAt { get; set; } = new();
	[Property] public List<int> Facings { get; set; } = new();
	[Property] public Vector3 StartFeet { get; set; }
	[Property] public float StartYaw { get; set; }

	Patrol? _route;
	float _elapsed;
	string? _playing;

	internal void SetRoute( HzxRoute route, System.Numerics.Vector3 feet, float yaw )
	{
		Points = route.Points.Select( p => new Vector3( p.Position.X, p.Position.Y, p.Position.Z ) ).ToList();
		Waits = route.Points.Select( p => p.Wait ).ToList();
		Actions = route.Points.Select( p => p.Action ).ToList();
		LookAt = route.Points.Select( p => new Vector3( p.LookAt.X, p.LookAt.Y, p.LookAt.Z ) ).ToList();
		Facings = route.Points.Select( p => p.Facing ).ToList();
		StartFeet = new Vector3( feet.X, feet.Y, feet.Z );
		StartYaw = yaw;
	}

	public float MaxHealth => 100;
	public float Health { get; private set; } = 100;
	public string State { get; private set; } = "patrol";

	float _scan, _interest, _memory, _hurt, _fire, _cooldown;
	int _burst;
	Vector3 _lastSeen, _post;
	Rotation _facing;
	PlayerController? _visible;
	SoundStream? _stream;
	SoundHandle? _voice;

	void Call( GuardCall call )
	{
		if ( !Mgs2TankerMount.Voices.TryGetValue( call, out var samples ) ) return;
		if ( _cooldown > 0 && call is not (GuardCall.Hurt or GuardCall.Down) ) return;
		StopVoice();
		_stream = new SoundStream( GuardAudio.Rate, 1 );
		_stream.WriteData( samples.AsSpan() );
		_voice = _stream.Play( 0.85f, 1 );
		_voice.Position = WorldPosition + Vector3.Up * 56;
		_voice.SpacialBlend = 1;
		_voice.DistanceAttenuation = true;
		_voice.Distance = 1400;
		_stream.Close();
		_cooldown = samples.Length / (float)GuardAudio.Rate + 0.12f;
	}

	void StopVoice()
	{
		if ( _voice is { IsValid: true } ) _voice.Stop( 0.04f );
		_stream?.Dispose();
		_stream = null;
		_voice = null;
	}

	protected override void OnDestroy()
	{
		StopVoice();
		_report?.Dispose();
	}

	PointLight? _flash;
	float _lightTime;
	SoundStream? _report;
	static readonly short[] Report = GuardAudio.RifleReport();

	void FireEffect()
	{
		var muzzle = WorldPosition + WorldRotation * new Vector3( -3, -36, 56 );
		if ( !_flash.IsValid() )
		{
			var go = new GameObject( true, "rifle flash" ) { Parent = GameObject };
			_flash = go.AddComponent<PointLight>();
			_flash.Radius = 114;
			_flash.Shadows = false;
			_flash.LightColor = new Color( 2.5f, 1.2f, 0.35f );
		}
		_flash.WorldPosition = muzzle;
		_flash.Enabled = true;
		_lightTime = 0.055f;
		_report?.Dispose();
		_report = new SoundStream( GuardAudio.Rate, 1 );
		_report.WriteData( Report.AsSpan() );
		var sound = _report.Play( 0.6f, 1 );
		sound.Position = muzzle;
		sound.SpacialBlend = 1;
		sound.DistanceAttenuation = true;
		sound.Distance = 1450;
		_report.Close();
	}

	void Play( string clip, bool restart = false )
	{
		if ( !restart && clip == _playing ) return;
		if ( GetComponent<SkinnedModelRenderer>() is not { } r ) return;
		r.Sequence.Name = clip;
		r.Sequence.Looping = clip != SoldierModel.Hit && clip != SoldierModel.Fall;
		r.Sequence.Time = 0;
		_playing = clip;
	}

	void Component.IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( IsProxy || Health <= 0 || damage.Damage <= 0 ) return;
		bool head = !damage.IsExplosion && damage.Position.z - WorldPosition.z >= 58;
		Health = System.MathF.Max( 0, Health - damage.Damage * (head ? 4 : 1) );
		var source = damage.Attacker.IsValid() ? damage.Attacker.WorldPosition : damage.Origin;
		AlertOthers( source );
		if ( Health <= 0 )
		{
			State = "down";
			if ( GetComponent<ModelCollider>() is { } body ) body.Enabled = false;
			Play( SoldierModel.Fall, true );
			Call( GuardCall.Down );
			return;
		}
		Notice( source, true );
		_hurt = 0.68f;
		_fire = 1.15f;
		Play( SoldierModel.Hit, true );
		Call( GuardCall.Hurt );
	}

	void Notice( Vector3 point, bool confirmed )
	{
		if ( State == "patrol" )
		{
			_post = WorldPosition;
			_facing = WorldRotation;
		}
		if ( confirmed )
		{
			_interest = 1;
			if ( State != "alert" ) _fire = 0.85f;
			State = "alert";
		}
		else if ( State is "patrol" or "return" )
		{
			State = "search";
			Call( GuardCall.Suspicious );
		}
		_lastSeen = point;
		_memory = confirmed ? 6 : 3;
	}

	void AlertOthers( Vector3 source )
	{
		foreach ( var guard in Scene.GetAllComponents<Mgs2SoldierPatrol>() )
		{
			if ( guard == this || guard.Health <= 0 || guard.State == "alert" ) continue;
			var delta = guard.WorldPosition - WorldPosition;
			if ( delta.Length < 580 && System.MathF.Abs( delta.z ) < 86 )
				guard.Notice( source, true );
		}
	}

	Vector3 Eyes => WorldPosition + Vector3.Up * 58;
	bool Clear( Vector3 from, Vector3 to, PlayerController player ) =>
		!Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" ).Run().Hit;

	void Scan()
	{
		_visible = null;
		float nearest = State == "alert" ? 1150 : 790;
		foreach ( var p in Scene.GetAllComponents<PlayerController>() )
		{
			if ( p.Components.GetInAncestorsOrSelf<IDamageable>() is { MaxHealth: > 0, Health: <= 0 } ) continue;
			var d = p.EyePosition - Eyes;
			if ( d.Length >= nearest || System.MathF.Abs( d.z ) > 280 ) continue;
			float dot = Vector3.Dot( WorldRotation * Vector3.Right, d.Normal );
			if ( d.Length > 58 && dot < (State == "alert" ? 0.05f : 0.74f) )
			{
				if ( State == "patrol" && d.Length < Hearing && p.Velocity.Length > 155 && Clear( Eyes, p.EyePosition, p ) )
					Notice( p.WorldPosition, false );
				continue;
			}
			if ( !Clear( Eyes, p.EyePosition, p ) ) continue;
			_visible = p;
			nearest = d.Length;
		}
		if ( !_visible.IsValid() )
		{
			if ( State == "alert" && _memory > 5.8f ) Call( GuardCall.Pursue );
			_interest = System.MathF.Max( 0, _interest - 0.1f );
			return;
		}
		bool wasAlert = State == "alert";
		_interest += nearest < 135 ? 0.6f : nearest < 400 ? 0.23f : 0.11f;
		Notice( _visible.WorldPosition, wasAlert || _interest >= 1 );
		if ( !wasAlert && State == "alert" )
		{
			_cooldown = 0;
			Call( GuardCall.Alert );
			AlertOthers( _lastSeen );
		}
	}

	void Shoot( PlayerController player )
	{
		var target = Vector3.Lerp( player.WorldPosition, player.EyePosition, 0.74f );
		var origin = Eyes - Vector3.Up * 6;
		if ( !Clear( origin, target, player ) ) return;
		FireEffect();
		if ( _burst == 0 && _cooldown <= 0 && _salvos++ % 4 == 1 ) Call( GuardCall.Fire );
		_fire = ++_burst < 3 ? 0.16f : 1.65f;
		if ( _burst == 3 ) _burst = 0;
		var info = new DamageInfo( 5, GameObject, GameObject ) { Origin = origin, Position = target };
		player.Components.GetInAncestorsOrSelf<IDamageable>()?.OnDamage( info );
	}

	int _salvos;
	bool Step( Vector3 direction )
	{
		var step = direction * (Patrol.WalkSpeed * Units.Scale * Time.Delta);
		var next = WorldPosition + step;
		// Probe the full standing width, then require a walkable landing.
		var hit = Scene.Trace.Ray( WorldPosition + Vector3.Up * 34, next + direction * 12 + Vector3.Up * 34 )
			.Radius( 11 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( hit.Hit || hit.StartedSolid ) return false;
		var floor = Scene.Trace.Ray( next + Vector3.Up * 9, next - Vector3.Up * 10 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( !floor.Hit || floor.Normal.z < 0.65f ) return false;
		WorldPosition = floor.HitPosition;
		return true;
	}

	protected override void OnUpdate()
	{
		if ( IsProxy || Scene.IsEditor ) return;
		if ( _voice is { IsValid: true } ) _voice.Position = Eyes;
		if ( _flash.IsValid() && (_lightTime -= Time.Delta) <= 0 ) _flash.Enabled = false;
		if ( Health <= 0 ) return;
		float dt = Time.Delta;
		_fire -= dt;
		_cooldown -= dt;
		_memory -= dt;
		_hurt -= dt;
		if ( _hurt > 0 ) return;
		_scan -= dt;
		if ( _scan <= 0 ) { Scan(); _scan = 0.1f; }
		if ( State != "patrol" )
		{
			if ( _memory <= 0 && State != "return" )
			{
				State = "return";
				_burst = 0;
				Call( GuardCall.Clear );
			}
			var delta = ((State == "return" ? _post : _lastSeen) - WorldPosition).WithZ( 0 );
			if ( State == "return" && (delta.Length < 3 || _memory < -10) )
			{
				// A door may have shut behind the search party. Never teleport
				// across it to rejoin the patrol.
				if ( delta.Length >= 3 )
				{
					_post = WorldPosition;
					Points.Clear();
					_route = null;
				}
				State = "patrol";
				WorldRotation = _facing;
				Play( SoldierModel.Stand );
			}
			else
			{
				if ( delta.Length > 1 )
				{
					var facing = Rotation.LookAt( delta.Normal ) * Rotation.FromYaw( 90 );
					WorldRotation = Rotation.Slerp( WorldRotation, facing, System.MathF.Min( 1, dt * 10 ) );
				}
				bool sees = State == "alert" && _visible.IsValid();
				if ( sees && _fire <= 0 && Vector3.Dot( WorldRotation * Vector3.Right, delta.Normal ) > 0.93f )
					Shoot( _visible! );
				bool move = State == "return" || (!sees && delta.Length > 40 && WorldPosition.Distance( _post ) < 220);
				Play( move && Step( delta.Normal ) ? SoldierModel.Walk : sees ? SoldierModel.Aim : SoldierModel.Stand );
				return;
			}
		}
		_route ??= Points.Count == 0 ? null : new Patrol(
			new HzxRoute( Points.Select( ( p, i ) => new HzxRoutePoint( new System.Numerics.Vector3( p.x, p.y, p.z ),
				i < LookAt.Count ? new System.Numerics.Vector3( LookAt[i].x, LookAt[i].y, LookAt[i].z ) : default,
				i < Actions.Count ? Actions[i] : 0,
				i < Waits.Count ? Waits[i] : 0, i < Facings.Count ? Facings[i] : 0 ) ).ToList() ),
			new System.Numerics.Vector3( StartFeet.x, StartFeet.y, StartFeet.z ), StartYaw );
		if ( _route is null ) return;
		_elapsed += Time.Delta;
		var s = _route.At( _elapsed );
		var at = Units.ToSbox( s.Feet );
		WorldPosition = new Vector3( at.X, at.Y, at.Z );
		// The authored wait, target and facing are authoritative. Give the
		// undecoded lookout actions a narrow scan or a raised rifle while waiting.
		float scan = s.Action is 4 or 15 ? 235 * MathF.Sin( _elapsed * 1.6f ) : 0;
		WorldRotation = SoldierFacing( s.Yaw + scan );
		Play( s.Walking ? SoldierModel.Walk : s.Action is 2 or 8 ? SoldierModel.Aim : SoldierModel.Stand );
	}

	/// <summary>A yaw (4096 a turn, 0 = MGS2 +z) as an s&amp;box rotation.</summary>
	internal static Rotation SoldierFacing( float yaw )
	{
		var q = Units.RotationToSbox( new System.Numerics.Vector3( 0, yaw, 0 ) );
		return new Rotation( q.X, q.Y, q.Z, q.W );
	}
}
