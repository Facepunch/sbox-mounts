using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Prey;

/// <summary>Smoke, sparks and light, made with what comes with s&amp;box.</summary>
internal static class TyphonEffects
{
	internal const string Smoke = "textures/particles/smoke/smoke_loop_a.vtex", Flame = "textures/particles/flame/flame_01_side.vtex", Ember = "textures/particles/flame/ember.vtex",
		Glow = "textures/particles/particle_glow_05.vtex", Spark = "textures/particles/spark_white.vtex", Ring = "textures/particles/particle_ring_wave.vtex";

	static readonly Dictionary<string, Sprite> sprites = new();

	static Sprite SpriteOf( string path )
	{
		if ( sprites.TryGetValue( path, out var sprite ) && sprite is not null )
			return sprite;
		try
		{
			return sprites[path] = Texture.Load( path ) is { } texture && texture.IsValid() ? Sprite.FromTexture( texture ) : null;
		}
		catch ( Exception )
		{
			return null;
		}
	}

	public static Color ColorOf( ShotLook look ) => look switch
	{
		ShotLook.Electric => new Color( 0.25f, 0.6f, 1f ),
		ShotLook.Psychic => new Color( 0.62f, 0.25f, 1f ),
		_ => new Color( 0.45f, 0.55f, 0.95f ),
	};

	/// <summary>One kind of particle, coming off an object.</summary>
	internal sealed record Layer( string Texture, Color Tint, float Alpha )
	{
		public int Most { get; init; } = 60;
		public float Rate { get; init; } = 20;
		public float Burst { get; init; }
		public float Life { get; init; } = 1;
		public float Size { get; init; } = 20;
		public float Radius { get; init; } = 10;
		public float Speed { get; init; } = 10;
		public float Rise { get; init; }
		public bool Additive { get; init; }

		/// <summary>One of the game's own films, instead of a texture.</summary>
		public TyphonPictures.Sheet Film { get; init; }

		/// <summary>How far to either side of upright it may be, in degrees.</summary>
		public float Lean { get; init; } = 180;

		/// <summary>How much of it moves along with the object.</summary>
		public float Along { get; init; }

		/// <summary>How long it keeps coming, in seconds.</summary>
		public float Duration { get; init; } = 600;
	}

	public static GameObject Emit( GameObject parent, Layer layer )
	{
		if ( Application.IsDedicatedServer || (layer.Film is { } film ? TyphonPictures.Film( film ) : SpriteOf( layer.Texture )) is not { } sprite )
			return null;

		// Made while it's off: an emitter takes its settings as it's turned on
		var go = new GameObject( parent, false, "particles" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var effect = go.AddComponent<ParticleEffect>();
		effect.MaxParticles = layer.Most;
		effect.Lifetime = new ParticleFloat( layer.Life * 0.7f, layer.Life * 1.3f );
		effect.StartVelocity = new ParticleFloat( layer.Speed * 0.4f, layer.Speed );
		effect.Damping = 0.8f;
		effect.LocalSpace = layer.Along;
		effect.ApplyColor = true;
		effect.Tint = layer.Tint;
		effect.ApplyAlpha = true;
		effect.Alpha = new ParticleFloat
		{
			Type = ParticleFloat.ValueType.Curve,
			Evaluation = ParticleFloat.EvaluationType.Life,
			CurveA = new Curve( new Curve.Frame( 0, 0 ), new Curve.Frame( 0.15f, layer.Alpha ), new Curve.Frame( 0.6f, layer.Alpha * 0.7f ), new Curve.Frame( 1, 0 ) ),
		};
		effect.ApplyShape = true;
		effect.Scale = new ParticleFloat( layer.Size * 0.6f, layer.Size * 1.3f );
		effect.ApplyRotation = true;
		effect.Roll = new ParticleFloat( -layer.Lean, layer.Lean );
		effect.Force = layer.Rise != 0;
		effect.ForceDirection = Vector3.Up * layer.Rise;

		var emitter = go.AddComponent<ParticleSphereEmitter>();
		emitter.Radius = layer.Radius;
		emitter.Velocity = layer.Speed * 0.5f;
		emitter.Rate = layer.Rate;
		emitter.Burst = layer.Burst;
		emitter.Loop = false;
		emitter.Duration = layer.Duration;

		var renderer = go.AddComponent<ParticleSpriteRenderer>();
		renderer.Sprite = sprite;
		renderer.Additive = layer.Additive;
		renderer.Lighting = !layer.Additive;
		renderer.Shadows = false;
		renderer.DepthFeather = 8;
		go.Enabled = true;
		return go;
	}

	public static PointLight Light( GameObject parent, Color color, float strength, float radius )
	{
		if ( Application.IsDedicatedServer )
			return null;
		var go = new GameObject( parent, true, "light" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var light = go.AddComponent<PointLight>();
		light.LightColor = color * strength;
		light.Radius = radius;
		light.Shadows = false;
		return light;
	}

	/// <summary>What surrounds a Thermal, Voltaic or Etheric one. On every machine.</summary>
	public static void AddAura( Typhon npc )
	{
		if ( (npc.Kind.Aura != Aura.None || npc.Charge != Aura.None) && npc.GetComponent<TyphonAura>( true ) is null )
			OwnPart.AddTo<TyphonAura>( npc.GameObject );
	}

	/// <summary>A move begins. On every machine.</summary>
	public static void Begin( Typhon npc, Move move )
	{
		if ( Application.IsDedicatedServer || !npc.Ready )
			return;
		if ( npc.Effects.IsValid() )
			TyphonDress.Begin( npc, move );
		else if ( move.Kind is MoveKind.Shoot or MoveKind.Blast or MoveKind.Lift or MoveKind.Spawn or MoveKind.Raise or MoveKind.Control or MoveKind.Shock && move.Hits.Length > 0 )
		{
			var color = move.Kind == MoveKind.Spawn ? new Color( 0.9f, 0.5f, 0.25f ) : npc.Kind.Aura == Aura.Fire ? new Color( 1, 0.45f, 0.12f ) : ColorOf( move.Shot );
			TyphonCharge.Add( npc, move.Bone ?? "head_jnt", color, (npc.Shown.LastBegins + move.Hits[^1]) / move.Rate, npc.Kind.Radius * Space.Metre, move.Kind == MoveKind.Shock );
		}
		// What it does all of a sudden tears it apart
		if ( move.Kind is MoveKind.Shift or MoveKind.Double or MoveKind.Escape )
			TyphonGlitch.Shake( npc, 1.5f, 0.45f );
		else if ( move.Kind is MoveKind.Aside or MoveKind.Leap or MoveKind.Wall )
			TyphonGlitch.Shake( npc, 1.1f, 0.18f );
		else if ( move.Kind is MoveKind.Strike )
			TyphonGlitch.Shake( npc, 0.7f, 0.14f );

		if ( !npc.Effects.IsValid() && !npc.Kind.Mimics && move.Kind is MoveKind.Shift or MoveKind.Aside or MoveKind.Double or MoveKind.Escape )
		{
			// It goes by as a smear of black
			var trail = new GameObject( npc.GameObject, true, "trail" ) { LocalPosition = Vector3.Up * 40 };
			trail.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			Emit( trail, new Layer( Smoke, npc.Kind.Aura == Aura.Ether ? new Color( 0.1f, 0.07f, 0.2f ) : new Color( 0.02f, 0.02f, 0.03f ), 0.85f ) { Rate = 220, Most = 160, Life = 0.55f, Size = 34, Radius = 20, Duration = 0.6f } );
			Emit( trail, new Layer( null, new Color( 0.012f, 0.012f, 0.018f ), 1 ) { Film = TyphonPictures.Tear, Rate = 26, Most = 20, Life = 0.7f, Size = 62, Radius = 18, Speed = 12, Lean = 30, Duration = 0.5f } );
			trail.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 2;
		}
	}

	/// <summary>Something goes off. Host only, and shown everywhere.</summary>
	/// <param name="own">Whoever does it shows what comes of it.</param>
	public static void Blast( Scene scene, Vector3 at, float radius, Aura aura, bool cystoid, bool own )
	{
		if ( cystoid )
			TyphonBurst.Make( scene, at, radius, BurstLook.Cystoid, "Play_Cystoid_Explode", TyphonDress.CystoidBurst );
		else if ( aura == Aura.Fire )
			TyphonBurst.Make( scene, at, radius, BurstLook.Fire, "Play_Phantom_Thermal_Thermogenesis_Eruption", TyphonDress.Eruption );
		else if ( aura == Aura.Electric )
			TyphonBurst.Make( scene, at, radius, BurstLook.Electric, "Play_Technopath_EMP_Blast", own ? TyphonBurst.Own : null );
		else
			TyphonBurst.Make( scene, at, radius, BurstLook.Kinetic, "Play_Telepath_Repel", own ? TyphonBurst.Own : null );
	}

	public static void Warn( Scene scene, Vector3 at, float radius ) => TyphonBurst.Make( scene, at, radius, BurstLook.Heat, "Play_Phantom_Thermal_Thermogenesis_Build", TyphonDress.WarmUp );

	/// <param name="heard">The one that does it doesn't make a sound of its own at that.</param>
	public static void Slam( Scene scene, Vector3 at, float radius, bool heard ) => TyphonBurst.Make( scene, at, radius * Space.Metre, BurstLook.Dust, heard ? "Play_Nightmare_mvmt_GroundStab" : null, TyphonDress.Footstep );

	/// <summary>One that leaves no body comes apart.</summary>
	public static void Burst( Typhon npc ) => TyphonBurst.Make( npc.Scene, npc.Middle, npc.Kind.Height * Space.Metre * 0.6f, npc.Kind.Suicidal ? BurstLook.Cystoid : BurstLook.Ink,
		npc.Kind.Suicidal ? null : npc.Kind.Mass > 1000 ? "Play_Apex_Dissapate" : "Play_CystoidNest_Explode", npc.Kind.Suicidal ? TyphonBurst.Own : npc.Kind.Mass > 1000 ? TyphonDress.Dissipate : TyphonDress.NestBurst );

	/// <summary>One that was never quite there is gone.</summary>
	public static void Vanish( Typhon npc ) => TyphonBurst.Make( npc.Scene, npc.Middle, 1.2f * Space.Metre, BurstLook.Ether, "Play_Phantom_Etheric_Aftermath_Smoke", TyphonDress.Vanished );

	/// <summary>Something goes off that every machine sees coming by itself.</summary>
	public static void Here( Typhon npc, BurstLook look, float radius )
	{
		if ( Application.IsDedicatedServer )
			return;
		var go = npc.Scene.CreateObject( true );
		go.Name = "Typhon burst";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldPosition = npc.Middle;
		Build( go, look, radius );
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 4;
	}

	static GameObject Around( GameObject parent, float height, string name )
	{
		var go = new GameObject( parent, true, name ) { LocalPosition = Vector3.Up * height };
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		return go;
	}

	/// <summary>What gives away one that isn't seen, to whoever looks closely.</summary>
	public static GameObject Wisps( Typhon npc )
	{
		float size = npc.Kind.Height * Space.Metre;
		var go = Around( npc.GameObject, size * 0.5f, "wisps" );
		Emit( go, new Layer( Smoke, new Color( 0.08f, 0.06f, 0.14f ), 0.12f ) { Rate = 5, Most = 14, Life = 1.3f, Size = size * 0.6f, Radius = size * 0.2f, Speed = 8 } );
		return go;
	}

	/// <summary>What hangs about the head of someone whose mind isn't their own.</summary>
	public static GameObject Taken( GameObject npc, float eyes )
	{
		if ( Application.IsDedicatedServer )
			return null;
		var go = Around( npc, eyes, "taken" );
		Emit( go, new Layer( Glow, new Color( 0.55f, 0.2f, 1 ), 0.5f ) { Rate = 14, Most = 20, Life = 0.5f, Size = 14, Radius = 5, Speed = 5, Along = 0.9f, Additive = true } );
		Emit( go, new Layer( Smoke, new Color( 0.1f, 0.03f, 0.2f ), 0.7f ) { Rate = 18, Most = 30, Life = 0.9f, Size = 10, Radius = 6, Speed = 10, Rise = 30, Along = 0.4f } );
		Light( go, new Color( 0.55f, 0.2f, 1 ), 1.5f, 90 );
		return go;
	}

	/// <summary>What gathers around a Telepath for as long as it takes, all the more of it.</summary>
	public static void Gather( GameObject on, Color color, float lasts )
	{
		Emit( on, new Layer( Ring, color, 0.35f ) { Rate = 2.5f, Most = 12, Life = 0.9f, Size = 150, Radius = 4, Speed = 2, Along = 1, Duration = lasts, Additive = true } );
		Emit( on, new Layer( Ember, color, 1 ) { Rate = 60, Most = 120, Life = 1, Size = 3, Radius = 130, Speed = 20, Rise = 60, Duration = lasts, Additive = true } );
	}

	/// <summary>A body coming apart, and what comes of that together.</summary>
	public static void BuildGenesis( GameObject on, float lasts )
	{
		Emit( on, new Layer( Smoke, new Color( 0.015f, 0.015f, 0.02f ), 0.95f ) { Rate = 55, Most = 130, Life = 1, Size = 24, Radius = 26, Speed = 30, Rise = 25, Duration = lasts } );
		Emit( on, new Layer( Ember, new Color( 1, 0.55f, 0.25f ), 1 ) { Rate = 30, Most = 50, Life = 1, Size = 2.5f, Radius = 30, Speed = 25, Rise = 90, Duration = lasts, Additive = true } );
		Light( on, new Color( 1, 0.5f, 0.25f ), 2.5f, 160 );
	}

	internal static void Build( GameObject on, BurstLook look, float radius )
	{
		switch ( look )
		{
			case BurstLook.Ether:
				Emit( on, new Layer( Smoke, new Color( 0.12f, 0.09f, 0.24f ), 0.9f ) { Burst = 36, Rate = 0, Life = 1.2f, Size = radius * 0.7f, Radius = radius * 0.5f, Speed = 70 } );
				break;

			case BurstLook.Fire:
				Emit( on, new Layer( Flame, new Color( 1, 0.5f, 0.18f ), 1 ) { Burst = 60, Rate = 90, Duration = 0.7f, Most = 160, Life = 0.7f, Size = radius * 0.35f, Radius = radius * 0.6f, Speed = 60, Rise = 220, Additive = true } );
				Emit( on, new Layer( Ember, new Color( 1, 0.6f, 0.25f ), 1 ) { Burst = 50, Rate = 0, Life = 1.4f, Size = 3, Radius = radius * 0.6f, Speed = 200, Rise = 120, Additive = true } );
				Emit( on, new Layer( Smoke, new Color( 0.1f, 0.09f, 0.08f ), 0.5f ) { Burst = 14, Rate = 0, Life = 2, Size = radius * 0.6f, Radius = radius * 0.5f, Speed = 40, Rise = 60 } );
				break;

			case BurstLook.Heat:
				// Where it's about to burn
				Emit( on, new Layer( Ember, new Color( 1, 0.5f, 0.2f ), 1 ) { Rate = 70, Duration = 1, Most = 90, Life = 0.8f, Size = 3, Radius = radius * 0.7f, Speed = 20, Rise = 160, Additive = true } );
				Emit( on, new Layer( Glow, new Color( 1, 0.35f, 0.08f ), 0.35f ) { Rate = 14, Duration = 1, Life = 0.5f, Size = radius * 0.8f, Radius = radius * 0.4f, Speed = 5, Additive = true } );
				break;

			case BurstLook.Electric:
				Emit( on, new Layer( Spark, new Color( 0.4f, 0.7f, 1 ), 1 ) { Burst = 60, Rate = 0, Life = 0.4f, Size = 6, Radius = radius * 0.25f, Speed = 420, Additive = true } );
				Emit( on, new Layer( Glow, new Color( 0.2f, 0.5f, 1 ), 0.8f ) { Burst = 6, Rate = 0, Life = 0.3f, Size = radius * 0.9f, Radius = 4, Speed = 5, Additive = true } );
				break;

			case BurstLook.Psychic:
				Emit( on, new Layer( Ring, new Color( 0.6f, 0.25f, 1 ), 0.7f ) { Burst = 5, Rate = 0, Life = 0.45f, Size = radius, Radius = 4, Speed = 5, Additive = true } );
				Emit( on, new Layer( Glow, new Color( 0.5f, 0.2f, 1 ), 0.7f ) { Burst = 8, Rate = 0, Life = 0.4f, Size = radius * 0.7f, Radius = 6, Speed = 40, Additive = true } );
				break;

			case BurstLook.Cystoid:
				Emit( on, new Layer( Smoke, new Color( 0.5f, 0.42f, 0.12f ), 0.6f ) { Burst = 18, Rate = 0, Life = 1.1f, Size = radius * 0.6f, Radius = radius * 0.25f, Speed = 90 } );
				Emit( on, new Layer( Ember, new Color( 1, 0.8f, 0.3f ), 1 ) { Burst = 30, Rate = 0, Life = 0.7f, Size = 3, Radius = 6, Speed = 260, Additive = true } );
				break;

			case BurstLook.Dust:
				Emit( on, new Layer( Smoke, new Color( 0.45f, 0.42f, 0.38f ), 0.35f ) { Burst = 16, Rate = 0, Life = 1.4f, Size = radius * 0.6f, Radius = radius * 0.6f, Speed = 70 } );
				break;

			case BurstLook.Ink:
				Emit( on, new Layer( Smoke, new Color( 0.015f, 0.015f, 0.02f ), 0.95f ) { Burst = 60, Rate = 0, Most = 80, Life = 1.3f, Size = radius * 0.5f, Radius = radius * 0.6f, Speed = 80, Rise = -60 } );
				break;

			default:
				Emit( on, new Layer( Smoke, new Color( 0.03f, 0.03f, 0.05f ), 0.9f ) { Burst = 22, Rate = 0, Life = 0.8f, Size = radius * 0.5f, Radius = radius * 0.25f, Speed = 140 } );
				Emit( on, new Layer( Glow, new Color( 0.35f, 0.45f, 1 ), 0.6f ) { Burst = 6, Rate = 0, Life = 0.25f, Size = radius * 0.7f, Radius = 4, Speed = 5, Additive = true } );
				break;
		}

		var color = look switch
		{
			BurstLook.Fire or BurstLook.Heat => new Color( 1, 0.45f, 0.15f ),
			BurstLook.Electric => new Color( 0.3f, 0.6f, 1 ),
			BurstLook.Psychic => new Color( 0.6f, 0.25f, 1 ),
			BurstLook.Kinetic => new Color( 0.4f, 0.5f, 1 ),
			BurstLook.Cystoid => new Color( 1, 0.75f, 0.3f ),
			_ => Color.Black,
		};
		if ( color != Color.Black && Light( on, color, 6, radius * 3 ) is { } light )
			light.AddComponent<TyphonFlash>().Lasts = look == BurstLook.Heat ? 1 : 0.35f;
	}

	/// <summary>What a shot looks like on its way.</summary>
	internal static void BuildShot( GameObject on, ShotLook look, float size, Color? tint = null )
	{
		var color = tint ?? ColorOf( look );
		Emit( on, new Layer( Glow, color, 0.9f ) { Rate = 40, Life = 0.25f, Size = size * 1.6f, Radius = 1, Speed = 1, Along = 1, Additive = true } );
		if ( look == ShotLook.Electric )
			Emit( on, new Layer( Spark, color, 1 ) { Rate = 60, Life = 0.3f, Size = 4, Radius = size * 0.4f, Speed = 90, Additive = true } );
		else
			Emit( on, new Layer( Smoke, look == ShotLook.Psychic ? new Color( 0.12f, 0.04f, 0.2f ) : new Color( 0.02f, 0.02f, 0.03f ), 0.8f ) { Rate = 70, Most = 90, Life = 0.6f, Size = size, Radius = size * 0.2f, Speed = 8 } );
		Light( on, color, 3, 220 );
	}

	internal static void BuildAura( GameObject on, Aura aura, float size )
	{
		switch ( aura )
		{
			case Aura.Fire:
				Emit( on, new Layer( Flame, new Color( 1, 0.5f, 0.18f ), 0.8f ) { Rate = 26, Life = 0.5f, Size = size * 0.75f, Radius = size * 0.35f, Speed = 10, Rise = 130, Along = 0.8f, Additive = true } );
				Emit( on, new Layer( Glow, new Color( 1, 0.3f, 0.06f ), 0.22f ) { Rate = 8, Life = 0.5f, Size = size * 1.6f, Radius = size * 0.2f, Speed = 2, Rise = 30, Along = 0.9f, Additive = true } );
				Emit( on, new Layer( Ember, new Color( 1, 0.6f, 0.25f ), 1 ) { Rate = 9, Life = 1.1f, Size = 2, Radius = size * 0.8f, Speed = 14, Rise = 180, Along = 0.3f, Additive = true } );
				break;
			case Aura.Electric:
				Emit( on, new Layer( Spark, new Color( 0.4f, 0.7f, 1 ), 1 ) { Rate = 14, Life = 0.25f, Size = 3.5f, Radius = size * 0.7f, Speed = 130, Along = 0.6f, Additive = true } );
				break;
			case Aura.Ether:
				Emit( on, new Layer( Smoke, new Color( 0.13f, 0.1f, 0.26f ), 0.5f ) { Rate = 10, Life = 1.6f, Size = size * 1.3f, Radius = size * 0.6f, Speed = 10, Rise = 12, Along = 0.2f } );
				break;
		}
	}
}

/// <summary>How something that goes off looks.</summary>
public enum BurstLook { Kinetic, Fire, Heat, Electric, Psychic, Cystoid, Dust, Ink, Ether }

/// <summary>Something going off, seen on every machine.</summary>
public sealed class TyphonBurst : Component
{
	[Sync( SyncFlags.FromHost )] public BurstLook Look { get; set; }
	[Sync( SyncFlags.FromHost )] public float Radius { get; set; }

	/// <summary>The game's name for what's heard of it.</summary>
	[Sync( SyncFlags.FromHost )] public string Sound { get; set; }
	TimeSince age;

	/// <summary>The game's names for how it looks there, or <see cref="Own"/>.</summary>
	[Sync( SyncFlags.FromHost )] public string Effect { get; set; }

	/// <summary>For what's seen of it on the one that does it, and only heard here.</summary>
	internal const string Own = "own";

	public static void Make( Scene scene, Vector3 at, float radius, BurstLook look, string sound = null, string effect = null )
	{
		var go = scene.CreateObject( true );
		go.Name = "Typhon burst";
		go.Flags |= GameObjectFlags.NotSaved;
		go.WorldPosition = at;
		var burst = go.AddComponent<TyphonBurst>();
		(burst.Look, burst.Radius, burst.Sound, burst.Effect) = (look, radius, sound, effect);
		go.NetworkSpawn();
	}

	protected override void OnStart()
	{
		age = 0;
		if ( string.IsNullOrEmpty( Effect ) || !EffectPlayer.Works )
			TyphonEffects.Build( GameObject, Look, Radius );
		else if ( Effect != Own )
			EffectPlayer.Burst( Scene, WorldPosition, Effect.Contains( "PhantomGenesis" ) ? Vector3.Forward : Vector3.Up, Effect.Split( ',' ) );
		TyphonSpot.Put( GameObject, Sound );
	}

	protected override void OnUpdate()
	{
		if ( age > 6 && !IsProxy )
			DestroyGameObject();
	}
}

/// <summary>A light that fades away.</summary>
public sealed class TyphonFlash : Component
{
	public float Lasts { get; set; } = 0.35f;
	TimeSince age;
	Color color;

	protected override void OnStart()
	{
		age = 0;
		color = GetComponent<PointLight>()?.LightColor ?? Color.Black;
	}

	protected override void OnUpdate()
	{
		if ( GetComponent<PointLight>() is not { } light )
			return;
		light.LightColor = color * Math.Clamp( 1 - age / Lasts, 0, 1 );
		if ( age > Lasts )
			light.Enabled = false;
	}
}

/// <summary>What gathers where a Typhon is about to shoot from.</summary>
public sealed class TyphonCharge : Component
{
	Typhon npc;
	string bone, action;
	float lasts, size;
	Color color;
	PointLight light;
	TimeSince age;
	bool grows;

	/// <param name="grows">It's something to get away from.</param>
	internal static void Add( Typhon npc, string bone, Color color, float lasts, float size, bool grows = false )
	{
		var go = new GameObject( npc.GameObject, true, "charge" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var charge = go.AddComponent<TyphonCharge>();
		(charge.npc, charge.bone, charge.color, charge.lasts, charge.size, charge.action, charge.grows) = (npc, bone, color, lasts, size, npc.Action, grows);
	}

	protected override void OnStart()
	{
		age = 0;
		Follow();
		TyphonEffects.BuildShot( GameObject, ShotLook.Kinetic, size * 0.7f, color );
		if ( grows )
			TyphonEffects.Gather( GameObject, color, lasts );
		light = GetComponentInChildren<PointLight>();
		if ( light.IsValid() )
			light.LightColor = color;
	}

	void Follow() => WorldPosition = npc.BonePosition( bone ) + npc.WorldRotation.Forward * size * 1.2f;

	protected override void OnUpdate()
	{
		if ( !npc.IsValid() || npc.Action != action || age > lasts )
		{
			DestroyGameObject();
			return;
		}
		Follow();
		if ( light.IsValid() )
		{
			light.LightColor = color * (1 + (grows ? 14 : 5) * age / lasts);
			if ( grows )
				light.Radius = 220 + 420 * age / lasts;
		}
	}
}

/// <summary>The fire, lightning or ether around some Phantoms: seen on every machine, and felt by who comes close.</summary>
public sealed class TyphonAura : Component
{
	const float Tick = 0.5f;

	/// <summary>What it's full of now, how far that reaches in metres, and how much it hurts each time.</summary>
	Aura Now => npc.Charge != Aura.None ? npc.Charge : npc.Kind.Aura;
	(float Reach, float Harm) Strength => npc.Charge == Aura.None ? (1.6f, 2) : npc.Kind.Mimics ? (3, 2) : (5.75f, 3);

	readonly List<(string Bone, GameObject Source)> sources = new();
	Typhon npc;
	PointLight light;
	Color color;
	TimeUntil next;

	protected override void OnStart()
	{
		npc = GetComponent<Typhon>();
		if ( npc?.Assets is not { } assets || Application.IsDedicatedServer )
			return;

		var bones = assets.Model.Bones.AllBones.Select( x => x.Name ).ToArray();
		float size = npc.Kind.Radius * Space.Metre;
		foreach ( var wanted in npc.Effects.IsValid() ? Array.Empty<string>() : new[] { "head_jnt", "spine1_jnt", "spine3_jnt", "l_upperArm_jnt", "r_upperArm_jnt", "l_middle05_jnt", "r_middle05_jnt", "l_lowerLeg_jnt", "r_lowerLeg_jnt", "spine02_jnt", "spine03_jnt" } )
		{
			if ( bones.FirstOrDefault( x => x.Equals( wanted, StringComparison.OrdinalIgnoreCase ) ) is not { } bone )
				continue;
			var source = new GameObject( GameObject, true, bone );
			source.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			TyphonEffects.BuildAura( source, Now, size );
			sources.Add( (bone, source) );
		}

		if ( Now == Aura.Electric )
			TyphonStatic.Need( Scene );
		color = Now switch { Aura.Fire => new Color( 1, 0.45f, 0.15f ), Aura.Electric => new Color( 0.25f, 0.55f, 1 ), _ => new Color( 0.4f, 0.3f, 0.9f ) };
		light = TyphonEffects.Light( GameObject, color, 2, 260 );
		if ( light.IsValid() )
			light.LocalPosition = Vector3.Up * npc.Kind.Height * Space.Metre * 0.6f;
	}

	protected override void OnUpdate()
	{
		if ( !npc.IsValid() || npc.Dying || Now == Aura.None )
		{
			// It goes out as the body falls
			foreach ( var (_, source) in sources )
				source?.Destroy();
			sources.Clear();
			light?.DestroyGameObject();
			Destroy();
			return;
		}

		foreach ( var (bone, source) in sources )
		{
			if ( source.IsValid() )
				source.WorldPosition = npc.BonePosition( bone );
		}

		if ( light.IsValid() )
		{
			bool flares = npc.Charge != Aura.None && !npc.Kind.Mimics;
			light.Radius = flares ? 420 : 260;
			float flicker = Now == Aura.Electric ? (Game.Random.Float() < 0.15f ? 2.5f : 0.7f) : 1 + 0.3f * MathF.Sin( Time.Now * 19 ) * MathF.Sin( Time.Now * 7 );
			light.LightColor = Color.Lerp( light.LightColor, color * (flares ? 5 : 2) * flicker, 0.35f );
		}

		// One without its player does no harm, so that they can get back in
		if ( !Networking.IsHost || !next || npc.Playable && npc.Pilot is null )
			return;
		next = Tick;
		var (reach, harm) = Strength;
		foreach ( var victim in Typhon.Victims( Scene, npc.Middle, reach * Space.Metre, npc ).ToArray() )
		{
			if ( !npc.Minds( victim ) )
				continue;
			// Not as bad further out
			float far = Typhon.MiddleOf( victim ).Distance( npc.Middle ) / Space.Metre;
			npc.Hurt( victim, far > 3 ? harm * 0.5f : harm, (victim.WorldPosition - WorldPosition).WithZ( 0 ).Normal, Now == Aura.Fire && npc.Charge == Aura.Fire ? "burn" : null );
			if ( Now == Aura.Electric )
				Typhon.StunRobot( victim );
		}
	}
}
