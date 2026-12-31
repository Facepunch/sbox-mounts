using System;

namespace FromSoftware;

/// <summary>
/// One kind of particle of a fire. Its picture has several frames next to each other. Sizes are in meters, and grow over the life of a
/// particle by <paramref name="Growth"/>. Speeds are in units per second.
/// </summary>
record FlameLayer( string Picture, int Columns, int Rows, int Level, float Rate, float Life, Vector2 Size, Vector2 Start, Vector2 Growth,
	float Spread, float Speed, float Rise, float Strength, bool Turns )
{
	const string Pictures = "mount://dsr/sfx/FRPG_SfxBnd_CommonEffects/";
	const float Meter = 39.37f;

	static readonly Dictionary<string, Sprite> sprites = [];

	public Color Color { get; init; } = new( 1, 0.28f, 0.047f );

	/// <summary>How far above the fire it starts, in meters.</summary>
	public float Height { get; init; }

	public void AddTo( GameObject fire )
	{
		if ( FindSprite() is not { } sprite ) return;
		var part = new GameObject( fire, true, Picture ) { LocalPosition = Vector3.Up * (Height * Meter) };
		var effect = part.AddComponent<ParticleEffect>();
		(effect.MaxParticles, effect.Lifetime, effect.PreWarm) = (64, Life, Life);
		(effect.ApplyShape, effect.ApplyColor, effect.ApplyAlpha) = (false, false, false);
		(effect.SheetSequence, effect.SequenceFitToLifetime) = (true, true);
		effect.InitialVelocity = Vector3.Up * Speed;
		(effect.Force, effect.ForceDirection, effect.ForceScale) = (Rise > 0, Vector3.Up * Rise, 1);
		if ( Turns ) (effect.ApplyRotation, effect.InitialRoll) = (true, new ParticleFloat( 0, 360 ));
		effect.OnStep += ( particle, _ ) => Shape( particle );

		var renderer = part.AddComponent<ParticleSpriteRenderer>();
		(renderer.Sprite, renderer.Additive, renderer.Lighting, renderer.Scale) = (sprite, true, false, 1);
		var emitter = part.AddComponent<ParticleSphereEmitter>();
		(emitter.Radius, emitter.Velocity, emitter.Rate, emitter.Loop) = (Spread, 0, Rate, true);
	}

	void Shape( Particle particle )
	{
		var life = particle.LifeDelta;
		var size = Size * Vector2.Lerp( Start, Growth, life ) * (Meter * (0.75f + 0.5f * particle.Rand( 1 )));
		particle.Size = new Vector3( size.x, size.y, 0 );
		particle.Color = Color * Strength;
		particle.Alpha = MathF.Min( 1, MathF.Min( life * 5, (1 - life) * 2.5f ) );
	}

	/// <summary>The frames of its picture, cut out of one of the smaller sizes.</summary>
	Sprite FindSprite()
	{
		if ( sprites.TryGetValue( Picture, out var known ) && known.IsValid() ) return known;
		if ( Texture.Load( Pictures + Picture + ".vtex" ) is not { IsError: false } sheet ) return null;
		int width = Math.Max( 1, sheet.Width >> Level ), height = Math.Max( 1, sheet.Height >> Level );
		int across = width / Columns, down = height / Rows;
		var pixels = sheet.GetPixels( Level );
		if ( pixels is null || pixels.Length < width * height ) return null;

		var frames = new List<Texture>();
		for ( var i = 0; i < Columns * Rows; i++ )
		{
			var frame = new Color32[across * down];
			for ( var y = 0; y < down; y++ )
				Array.Copy( pixels, (i / Columns * height / Rows + y) * width + i % Columns * across, frame, y * across, across );
			frames.Add( Texture.Create( across, down ).WithData( frame.SelectMany( x => new[] { x.r, x.g, x.b, x.a } ).ToArray() ).Finish() );
		}

		return sprites[Picture] = frames.Count == 1 ? Sprite.FromTexture( frames[0] ) : Sprite.FromTextures( frames, 15 );
	}
}

/// <summary>The flame of a torch or a candle in a map. Its light is a lamp of its own.</summary>
[Hide]
public sealed class MapFlame : Component
{
	/// <summary>A map has up to a hundred, so only those near the camera burn. Once lit, one stays so a little further away.</summary>
	const float Near = 2400, Far = 2800;
	const float Interval = 0.25f;

	static readonly Color torchColor = new( 1, 0.43f, 0.11f );

	/// <summary>The game's own torch, effect 530.</summary>
	static readonly FlameLayer[] torch =
	[
		new( "s20018", 8, 8, 1, 6.7f, 1.5f, 1.2f, 1, 0.4f, 1, 10, 4, 2.5f, false ) { Color = torchColor, Height = 0.4f },
		new( "s20030", 8, 5, 2, 2, 1, new( 0.3f, 0.6f ), 1, 0.75f, 1, 15, 4, 1.5f, true ) { Height = 0.12f },
		new( "s01037", 1, 1, 0, 3, 1.33f, 0.5f, 2.5f, 3, 0, 0, 0, 0.12f, false ) { Color = torchColor, Height = 0.12f }
	];

	/// <summary>The game's own candle, effect 511.</summary>
	static readonly FlameLayer[] candle =
	[
		new( "s00016", 1, 1, 0, 6, 0.67f, new( 0.15f, 0.25f ), 1, new( 1, 1.2f ), 0, 0, 9, 1, false ) { Color = Color.White, Height = 0.05f },
		new( "s01037", 1, 1, 0, 1.5f, 1.33f, 0.5f, 2, 2.5f, 0, 0, 0, 0.06f, false ) { Color = torchColor }
	];

	[Property] public bool IsCandle { get; set; }

	GameObject _fire;
	RealTimeUntil _nextLook;

	protected override void OnUpdate()
	{
		if ( !_nextLook || !Scene.Camera.IsValid() ) return;
		_nextLook = Interval;
		var burns = WorldPosition.Distance( Scene.Camera.WorldPosition ) < (_fire.IsValid() ? Far : Near);
		if ( burns == _fire.IsValid() ) return;
		if ( !burns )
		{
			_fire.Destroy();
			_fire = null;
			return;
		}

		_fire = new GameObject( GameObject, true, "fire" ) { NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved };
		foreach ( var layer in IsCandle ? candle : torch ) layer.AddTo( _fire );
	}

	protected override void OnDisabled()
	{
		_fire?.Destroy();
		_fire = null;
	}
}
