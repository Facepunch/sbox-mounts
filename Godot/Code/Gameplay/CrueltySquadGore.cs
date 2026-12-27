using System;

namespace CrueltySquad;

/// <summary>Blood: the spray a hit on flesh throws (weapon.gd's damage_particle) and the splats gibs leave.</summary>
public static class CrueltySquadGore
{
	const float Inch = 39.3701f;
	const int MaxDecals = 300;
	static readonly Queue<GameObject> Decals = new();
	static Texture _white;

	/// <summary>
	/// weapon.gd's damage_particle() on flesh: Blood_Particle.tscn and Blood_Particle3.tscn at the hit, both turned at
	/// random (<see cref="Burst"/> and <see cref="Jet"/>). <paramref name="away"/> isn't the game's: its blood goes
	/// wherever the random turn sends it.
	/// </summary>
	public static void Spray( Scene scene, Vector3 at, Vector3 away )
	{
		Burst( scene, at );
		Jet( scene, at );
	}

	/// <summary>What a bored head throws out each tick: one of the two, at random (Enemy_Torso.gd).</summary>
	public static void Spurt( Scene scene, Vector3 at )
	{
		if ( Random.Shared.Next( 2 ) == 0 )
			Jet( scene, at );
		else
			Burst( scene, at );
	}

	static Texture _fleck;

	/// <summary>
	/// Blood_Particle.tscn: 100 flecks of blood.png (unshaded, psx.shader) from a ball 0.17 m across, thrown every way at
	/// about 6.1 m/s, gone in 0.12 s (less up to 30%); gravity 10. The node's 0.123 scale shrinks where they start and how
	/// fast they go, but not the flecks: ParticlesMaterial sets each one's size to its own scale, 0.21 m (less up to 32%).
	/// They're quads turned every which way rather than facing the camera, so most are seen edge-on: shards.
	/// </summary>
	public static void Burst( Scene scene, Vector3 at )
	{
		if ( scene is null )
			return;
		var random = Random.Shared;

		var go = scene.CreateObject( true );
		go.Name = "blood burst";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = at;

		var effect = go.AddComponent<ParticleEffect>();
		effect.MaxParticles = 100;
		effect.Force = true;
		effect.ForceDirection = Vector3.Down * 10 * Inch;
		effect.Collision = false;
		effect.ApplyColor = false;
		effect.ApplyRotation = true;

		var renderer = go.AddComponent<ParticleSpriteRenderer>();
		_fleck ??= Texture.Load( $"mount://crueltysquad/{CrueltySquadMount.BloodFleckTexturePath}" );
		_white ??= Texture.White;
		renderer.Sprite = Sprite.FromTexture( _fleck is { IsValid: true } ? _fleck : _white );
		renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
		renderer.Lighting = false;

		for ( var i = 0; i < 100; i++ )
		{
			effect.Lifetime = 0.12f * (1 - random.Float( 0, 0.3f ));
			var p = effect.Emit( at + Vector3.Random * 1.37f * 0.123f * Inch, 0 );
			if ( p is null )
				break;
			p.Velocity = Vector3.Random.Normal * 49.68f * 0.123f * Inch;
			// A turned quad, seen from wherever: as wide, and foreshortened the other way by its tilt.
			var size = 0.21f * (1 - random.Float( 0, 0.32f )) * Inch;
			p.Size = new Vector3( size, size * MathF.Abs( MathF.Cos( random.Float( 0, MathF.PI / 2 ) ) ), 1 );
			p.Angles = new Angles( 0, 0, random.Float( -180, 180 ) );
			p.Color = Color.White;
			p.Alpha = 1;
		}

		go.AddComponent<CrueltySquadDebris>().Lifetime = 0.5f;
	}

	/// <summary>
	/// Blood_Particle3.tscn: a thin jet of red pixels (0.077 m quads at scale 0.34: 2.6 cm, lit) squirted one random way, 1.5° of
	/// spread, at 13.7 m/s (54.3, less up to 6%, at its 0.123 scale and 2.05 speed), falling at 38.8 m/s² (9.237, felt
	/// 2.05² as hard). One shot of 1105 of them, let out over its 0.29 s, each living up to that long
	/// (lifetime_randomness 1).
	/// </summary>
	public static void Jet( Scene scene, Vector3 at )
	{
		if ( scene is null )
			return;

		var go = scene.CreateObject( true );
		go.Name = "blood jet";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = at;

		var effect = go.AddComponent<ParticleEffect>();
		effect.MaxParticles = 1105;
		effect.Force = true;
		effect.ForceDirection = Vector3.Down * 9.237f * 2.05f * 2.05f * Inch;
		effect.Collision = false;
		effect.ApplyColor = false;

		var renderer = go.AddComponent<ParticleSpriteRenderer>();
		_white ??= Texture.White;
		renderer.Sprite = Sprite.FromTexture( _white );
		renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
		renderer.Lighting = true;

		var jet = go.AddComponent<CrueltySquadBloodJet>();
		jet.Effect = effect;
		jet.Direction = Vector3.Random.Normal;
		go.AddComponent<CrueltySquadDebris>().Lifetime = 0.7f;
	}

	/// <summary>
	/// Blood thrown from a wound onto what's behind and below it: a splatter on the first surface within 2.5 m along the
	/// shot, and now and then one on the floor beneath.
	/// </summary>
	public static void Splatter( Scene scene, Vector3 at, Vector3 direction, GameObject victim )
	{
		if ( scene is null )
			return;

		void Try( Vector3 dir, float metres )
		{
			var tr = scene.Trace.Ray( at, at + dir * metres * Inch ).IgnoreGameObjectHierarchy( victim?.Root )
				.WithoutTags( "npc", "player", "debris", "trigger", "water" ).Run();
			if ( tr.Hit )
				Splat( scene, tr.HitPosition, tr.Normal, tr.GameObject, small: true );
		}

		if ( !direction.IsNearlyZero() )
			Try( (direction.Normal + Vector3.Random * 0.15f).Normal, 2.5f );
		if ( Random.Shared.Float() < 0.5f )
			Try( (Vector3.Down + Vector3.Random * 0.3f).Normal, 2.5f );
	}

	/// <summary>
	/// FleshDecal1.tscn: a 2 m plane of blood3.png in the game's red, flat on the surface at <paramref name="at"/> (or a
	/// smaller blood.png splatter). It's a sheet lying there, not a decal thrown at whatever is near, so nobody standing in
	/// it gets it on them. As in the game it goes again if it would hang over an edge.
	/// </summary>
	public static void Splat( Scene scene, Vector3 at, Vector3 normal, GameObject surface = null, bool small = false )
	{
		if ( scene is null || IsAlive( surface ) )
			return;
		var model = Model.Load( $"mount://crueltysquad/{(small ? CrueltySquadMount.BloodSplatterModel : CrueltySquadMount.BloodSplatModel)}" );
		if ( model is null || model.IsError )
			return;

		// align_up(): the plane's y along the normal, its x and z as near the world's as that lets them be.
		var ahead = -Vector3.Cross( new Vector3( 0, -1, 0 ), normal );
		var rotation = Rotation.LookAt( ahead.Length < 0.01f ? Vector3.Forward : ahead.Normal, normal );

		// Blooddecal.gd: RayCast to RayCast4, from 12.4 cm out to 1.3 cm in; all four have to find something there.
		var size = small ? 0.3f : 1;
		foreach ( var (x, z) in Corners )
		{
			var corner = at + rotation * new Vector3( -z, -x, 0 ) * size * Inch;
			if ( !scene.Trace.Ray( corner + normal * 0.12361f * Inch, corner - normal * 0.01339f * Inch )
				.WithoutTags( "npc", "player", "debris", "trigger", "water", "ragdoll" ).Run().Hit )
				return;
		}

		var go = scene.CreateObject( true );
		go.Name = "blood splat";
		go.NetworkMode = NetworkMode.Never;
		// A hair further out each time, so that splats on top of each other don't flicker.
		_lift = (_lift + 1) % 16;
		go.WorldPosition = at + normal * (0.1f + _lift * 0.01f);
		go.WorldRotation = rotation;
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = model;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		if ( surface.IsValid() && !surface.Tags.Has( "debris" ) )
			go.SetParent( surface, true );

		Decals.Enqueue( go );
		while ( Decals.Count > MaxDecals )
		{
			var oldest = Decals.Dequeue();
			if ( oldest.IsValid() )
				oldest.Destroy();
		}
	}

	static readonly (float X, float Z)[] Corners = [(0.800994f, 0.809252f), (-0.59639f, 0.688772f), (0.684101f, -0.748153f), (-0.923067f, -0.748153f)];
	static int _lift;

	/// <summary>Whether it's part of a player or a character: no blood sticks to those.</summary>
	static bool IsAlive( GameObject go ) => go.IsValid() && (go.Tags.Has( "player" ) || go.Tags.Has( "npc" ) || go.Tags.Has( "ragdoll" )
		|| go.Components.GetInAncestorsOrSelf<PlayerController>() is not null || go.Components.GetInAncestorsOrSelf<CrueltySquadNpc>() is not null);
}

/// <summary>
/// A flying gib or organ, moved as the game moves it (Kinematic_Physics_Object.gd) and not by the physics engine: thirty
/// times a second, or fifteen for all but the head, it goes on by its velocity, bounces off what it meets at 0.6 of its
/// speed and gains 22 m/s² downwards, spinning while it's going and lying flat when it isn't. The first landing after
/// 6⅔ seconds is the last (the head never stops for good). Flesh drips on its way and leaves a splat wherever it hits
/// at over 5 m/s. Players walk through it; shots knock it about.
/// </summary>
public sealed partial class CrueltySquadGib : Component, Component.IDamageable
{
	const float Inch = 39.3701f;
	const float Tick = 1 / 30f;
	const int MaxGibs = 150;
	static readonly Queue<GameObject> Gibs = new();

	/// <summary>
	/// The scenes' own values: how high the middle lies when it's down (the collision shape), mass, flesh, rotate_b and
	/// stay_active. Organs are none of those: no blood, no spinning.
	/// </summary>
	sealed record Kind( float Radius, float Mass, bool Flesh, bool Spins, bool StaysActive );
	static readonly Kind Chest = new( 0.19f, 5, true, true, false ), Leg = new( 0.105f, 3, true, true, false ), Arm = new( 0.053f, 3, true, true, false ),
		Head = new( 0.15885f, 1, true, true, true ), Organ = new( 0.01f, 3, false, false, false );

	static Kind KindOf( Model model )
	{
		var name = $"{model?.ResourcePath} {model?.Name}".ToLowerInvariant();
		return name.Contains( "chest_gib" ) ? Chest : name.Contains( "leg_gib" ) ? Leg : name.Contains( "arm_gib" ) ? Arm : name.Contains( "head_gib" ) ? Head : Organ;
	}

	[Property] public SoundEvent SlapSound { get; set; }

	Kind _kind = Organ;
	Rigidbody _body;
	ParticleEffect _drip;
	SoundHandle _slap;
	Vector3 _velocity, _from, _to;    // units a second; where it was last tick, and is now
	Vector3 _turn, _rest;             // Godot's rotation.x, y and z in radians, now and lying still (rot_changed)
	float _towards;                   // rot_towards_x
	float _pitch, _wait, _dripped;
	int _time = Random.Shared.Next( 0, 11 );
	int _settled;
	bool _finished, _wet, _grabbed, _active;
	RealTimeSince _loose = 1;

	/// <summary>damage() on one as it's made: thrown the way of the shot, and to lie any way up. Under 3 it just drops.</summary>
	public static void SpawnHit( Model model, Vector3 at, Vector3 direction, float damage, SoundEvent slap, Scene scene ) =>
		Spawn( model, at, Vector3.Zero, slap, scene )?.Knock( direction, damage );

	public static CrueltySquadGib Spawn( Model model, Vector3 at, Vector3 velocity, SoundEvent slap, Scene scene )
	{
		if ( model is null || model.IsError || scene is null )
			return null;

		var go = scene.CreateObject( true );
		go.Name = "gib";
		go.NetworkMode = NetworkMode.Never;
		// Sandbox's rules let nocollide_props through players and props, but not bullets through it.
		go.Tags.Add( "debris" );
		go.Tags.Add( "nocollide_props" );
		go.WorldPosition = at;
		go.WorldRotation = Rotation.Identity;
		go.AddComponent<ModelRenderer>().Model = model;

		// Only for shots to hit and the physics gun to hold: it stays off otherwise.
		var body = go.AddComponent<Rigidbody>( false );
		body.MotionEnabled = false;
		body.Enabled = true;
		go.AddComponent<ModelCollider>().Model = model;

		var gib = go.AddComponent<CrueltySquadGib>();
		gib.SlapSound = slap;
		gib._body = body;
		gib._kind = KindOf( model );
		gib._active = gib._kind.StaysActive;
		gib._pitch = 1 - gib._kind.Mass * 0.1f;
		gib._velocity = velocity;
		gib._from = gib._to = at;

		Gibs.Enqueue( go );
		while ( Gibs.Count > MaxGibs )
		{
			var oldest = Gibs.Dequeue();
			if ( oldest.IsValid() )
				oldest.Destroy();
		}
		return gib;
	}

	protected override void OnStart()
	{
		if ( !_kind.Flesh )
			return;
		_drip = AddComponent<ParticleEffect>();
		_drip.MaxParticles = 160;
		_drip.Lifetime = 1.04f;
		_drip.Force = true;
		_drip.ForceDirection = Vector3.Down * 8.425f * Inch;
		_drip.ApplyColor = false;
		var renderer = AddComponent<ParticleSpriteRenderer>();
		// The Texture setter goes back to the image by its file path, which a texture made in the mount (or White) has
		// none of: it draws nothing. A sprite made straight from the texture does.
		renderer.Sprite = Sprite.FromTexture( Texture.White );
		renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
	}

	protected override void OnUpdate()
	{
		if ( UpdateGrabbed() || _finished )
			return;

		// All but the head move every other tick, twice as far.
		var ticks = _active ? 1 : 2;
		_wait = MathF.Min( _wait + Time.Delta, Tick * ticks * 4 );
		while ( _wait >= Tick * ticks && !_finished )
		{
			_wait -= Tick * ticks;
			_time += ticks;
			Move( Tick * ticks );
		}
		if ( !GameObject.IsValid() )
			return;

		WorldPosition = _finished ? _to : Vector3.Lerp( _from, _to, _wait / (Tick * ticks) );
		Drip();
	}

	void Move( float dt )
	{
		_from = _to;
		var speed = _velocity.Length / Inch;

		if ( _kind.Spins )
		{
			_turn.z *= 0.5f;
			_turn.x += (_towards - _turn.x) * 0.5f;
		}
		if ( _kind.Spins && _velocity.WithZ( 0 ).Length / Inch > 0.4f )
			_towards -= speed;
		else
			_turn = _rest;
		Turn();

		var radius = _kind.Radius * Inch;
		SceneTrace Path( float size ) => Scene.Trace.Ray( _from, _from + _velocity * dt ).Radius( size ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "player", "npc", "debris", "ragdoll", "trigger", "ladder", "water" );
		var tr = Path( radius ).Run();
		if ( tr.StartedSolid )
			tr = Path( 0 ).Run(); // too near a wall for its size: only its middle counts
		var hit = tr.Hit && !tr.StartedSolid;
		_to = hit ? tr.EndPosition + tr.Normal * 0.05f : _from + _velocity * dt;

		if ( hit && (_time < 200 || _active) )
		{
			if ( speed > 5 && _kind.Flesh )
				CrueltySquadGore.Splat( Scene, tr.HitPosition, tr.Normal, tr.GameObject );
			if ( speed > 2 )
				Slap( tr.HitPosition );
			_velocity = Vector3.Reflect( _velocity, tr.Normal ) * 0.6f;
		}
		else if ( hit )
		{
			_finished = true;
			_turn = _rest;
			Turn();
			return;
		}

		// One that never stops for good still needn't be worked out while it lies there.
		_settled = hit && speed < 1 ? _settled + 1 : 0;
		if ( _settled > 30 )
		{
			_finished = true;
			return;
		}

		var wet = Scene.Trace.Ray( _to, _to + Vector3.Up ).WithTag( "water" ).HitTriggers().Run().Hit;
		if ( wet != _wet )
		{
			_wet = wet;
			_velocity = (_velocity * 0.5f).WithZ( 0 );
		}
		_velocity.z -= (_wet ? 2 : 22) * Inch * dt;

		// Out of the world.
		if ( _velocity.z < -150 * Inch )
			GameObject.Destroy();
	}

	/// <summary>Godot's rotation: about y (up), then x, then z.</summary>
	void Turn() => WorldRotation = Rotation.FromAxis( Vector3.Up, _turn.y.RadianToDegree() )
		* Rotation.FromAxis( new Vector3( 0, -1, 0 ), _turn.x.RadianToDegree() ) * Rotation.FromAxis( new Vector3( -1, 0, 0 ), _turn.z.RadianToDegree() );

	/// <summary>flesh_sound.tscn: never over -15.6 dB, its pitch wandering by a tenth from one bounce to the next.</summary>
	void Slap( Vector3 at )
	{
		if ( SlapSound is null )
			return;
		if ( _slap.IsValid() )
			_slap.Stop();
		_slap = Sound.Play( SlapSound, at );
		if ( !_slap.IsValid() )
			return;
		_pitch = Math.Clamp( _pitch + Random.Shared.Float( -0.1f, 0.1f ), 0.8f, 1.2f );
		_slap.Pitch = _pitch;
		_slap.Volume = 0.167f;
	}

	/// <summary>Blood_Particle2: specks let go as it flies, falling behind it, until it comes to rest.</summary>
	void Drip()
	{
		if ( _finished || !_drip.IsValid() )
			return;
		_dripped = MathF.Min( _dripped + Time.Delta * 120, 12 );
		for ( ; _dripped >= 1; _dripped-- )
		{
			// Anywhere along what it's covered this frame, or a fast one would leave clumps.
			var p = _drip.Emit( WorldPosition - _velocity * Time.Delta * Random.Shared.Float() + Vector3.Random * 1.2f, 0 );
			if ( p is null )
				return;
			p.Size = Vector3.One * Random.Shared.Float( 0.08f, 0.35f );
			p.Color = new Color( 1, 0, 0 );
			p.Alpha = 1;
		}
	}

	/// <summary>In a physics gun it's the physics engine's; let go of, it flies on from there and is awake for good (player_use()).</summary>
	bool UpdateGrabbed()
	{
		if ( !_body.IsValid() )
			return false;
		if ( _body.MotionEnabled && CrueltySquadNpc.HolderOf( Scene, GameObject ).IsValid() )
		{
			_grabbed = true;
			return true;
		}
		if ( !_body.MotionEnabled )
			_loose = 0;
		if ( !_grabbed && !_body.MotionEnabled )
			return false;
		// Its beam wakes the body up a moment before it has hold of it.
		if ( !_grabbed && _loose < 0.3f )
			return true;

		if ( _body.MotionEnabled )
			_velocity = _body.Velocity;
		_body.MotionEnabled = false;
		_grabbed = false;
		_finished = false;
		_active = true;
		_settled = 0;
		_wait = 0;
		_from = _to = WorldPosition;
		return false;
	}

	/// <summary>damage(): velocity −= collision_n × damage / mass. One that has come to rest for good only turns over.</summary>
	void Knock( Vector3 direction, float damage )
	{
		if ( damage < 3 || direction.IsNearlyZero() )
			return;
		direction = direction.Normal;
		_velocity += direction * MathF.Min( damage, 200 ) / _kind.Mass * Inch;
		_turn = new Vector3( MathF.Asin( Math.Clamp( direction.z, -1, 1 ) ), MathF.Atan2( direction.y, direction.x ), 0 );
		_rest = new Vector3( 0, Random.Shared.Float( -MathF.PI, MathF.PI ), Random.Shared.Float( -MathF.PI, MathF.PI ) );
		Turn();
		_settled = 0;
		if ( _active )
			_finished = false;
	}

	public void OnDamage( in DamageInfo damage ) => Knock( damage.Position - damage.Origin, damage.Damage );
}

/// <summary>Lets Blood_Particle3's 1105 pixels out evenly over its 0.29 s, as a one-shot Particles does.</summary>
public sealed partial class CrueltySquadBloodJet : Component
{
	const float Inch = 39.3701f;
	const float Life = 0.6f / 2.05f;
	const int Amount = 1105;

	public ParticleEffect Effect { get; set; }
	public Vector3 Direction { get; set; }

	float _time;
	int _out;

	protected override void OnUpdate()
	{
		if ( !Effect.IsValid() || _out >= Amount )
			return;
		_time += Time.Delta;
		var due = Math.Min( Amount, (int)(Amount * _time / Life) );
		var random = Random.Shared;
		for ( ; _out < due; _out++ )
		{
			Effect.Lifetime = Life * (1 - random.Float( 0, 1 ));
			var p = Effect.Emit( WorldPosition + Vector3.Random * 0.12f * 0.123f * Inch, 0 );
			if ( p is null )
				break;
			p.Velocity = (Direction + Vector3.Random * 0.026f).Normal * 54.3f * 0.123f * 2.05f * (1 - random.Float( 0, 0.06f )) * Inch;
			// billboard_keep_scale: the particle's own scale, which ParticlesMaterial sets without the node's 0.123.
			p.Size = Vector3.One * 0.077f * 0.34f * Inch;
			p.Color = new Color( 1, 0, 0 );
			p.Alpha = 1;
		}
	}
}
