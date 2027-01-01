using System;

namespace Source1.L4d;

/// <summary>
/// An acid pool's spitter_areaofdenial. The mount simulates its puddle but doesn't draw Refract particles, so this does.
/// It outlives the pool for a moment to fade out.
/// </summary>
[Hide]
public sealed class AcidPuddle : Renderer
{
	const string Puddle = "spitter_areaofdenial_base_refract";
	const float FadeTime = 1;
	[ThreadStatic] static VertexBuffer _vertices;
	readonly List<ParticleEffect> _patches = [];
	AcidPool _pool;
	string _mount;
	Material _material;
	SceneCustomObject _batch;
	TimeUntil? _faded;

	internal static AcidPuddle Create( AcidPool pool )
	{
		var go = new GameObject( pool.Scene, false, "Spitter acid puddle" ) { NetworkMode = NetworkMode.Never, WorldPosition = pool.WorldPosition };
		var puddle = go.AddComponent<AcidPuddle>();
		puddle._pool = pool;
		puddle._mount = pool.MountName;
		go.Enabled = true;
		return puddle;
	}

	/// <summary>The game runs one effect with a control point on each patch, so only the first patch splashes.</summary>
	internal void Add( Vector3 offset )
	{
		var effect = MountedEffects.Attach( _patches.Count == 0 ? "spitter_areaofdenial" : Puddle, GameObject, _mount, new Transform( offset ) );
		if ( !effect.IsValid() ) return;
		var puddle = (effect.Children.FirstOrDefault( child => child.Name == Puddle ) ?? effect).GetComponent<ParticleEffect>();
		puddle.OnParticleCreated += Settle;
		// Lifts each particle before it settles in the game, but after it here
		if ( puddle.GetComponent<SourceParticlePositionOffset>() is { } lift ) lift.Offset = Vector3.Zero;
		_patches.Add( puddle );
	}

	/// <summary>Its "Position Modify Place On Ground", which the mount skips: acid off a ledge has nothing to lie on.</summary>
	void Settle( Particle p )
	{
		var floor = _pool.IsValid() ? _pool.World( p.Position + Vector3.Up * 3, p.Position + Vector3.Down * 48 ) : default;
		if ( floor.Hit ) p.Position = floor.EndPosition + Vector3.Up * 1.5f;
		else p.Kill();
	}

	protected override void OnEnabled()
	{
		if ( !Graphics.IsAvailable ) return;
		_material = Material.FromShader( "shaders/source1/l4d2/spitter_goo.shader" );
		Attributes.Set( "GooNormal", Texture.Load( $"mount://{_mount}/materials/particle/warp_pool_01_normal.vtf.vtex" ) );
		Attributes.Set( "GooNoise", Texture.Load( $"mount://{_mount}/materials/liquids/water_noise.vtf.vtex" ) );
		_batch = new SceneCustomObject( Scene.SceneWorld ) { RenderOverride = Draw, Bounds = new BBox( WorldPosition - 320, WorldPosition + 320 ) };
		_batch.Flags.IsOpaque = false;
		_batch.Flags.IsTranslucent = true;
		_batch.Flags.CastShadows = false;
	}

	protected override void OnUpdate()
	{
		if ( _pool.IsValid() ) return;
		if ( _faded is null )
		{
			_faded = FadeTime;
			MountedEffects.StopEmission( GameObject );
			if ( Sounds.Sound( "SpitterZombie.Acid.fadeout", _mount ) is { } sound ) Sound.Play( sound, WorldPosition );
		}
		if ( _faded <= 0 ) GameObject.Destroy();
	}

	void Draw( SceneObject obj )
	{
		if ( !_material.IsValid() || !_patches.Any( patch => patch.IsValid() && patch.Particles.Count > 0 ) ) return;
		var vertices = _vertices ??= new VertexBuffer();
		vertices.Init( true );
		var fade = _faded is { } left ? (left / FadeTime).Clamp( 0, 1 ) : 1;
		var camera = Graphics.CameraRotation;
		foreach ( var patch in _patches )
		{
			if ( !patch.IsValid() ) continue;
			foreach ( var p in patch.Particles )
			{
				var alpha = p.Color.a * p.Alpha * fade;
				// Its two renderers: a smaller, fainter sprite facing the camera, then one flat on the ground
				Quad( p, camera * Rotation.FromRoll( p.Angles.roll ), 0.75f, alpha * 0.75f );
				Quad( p, Rotation.FromYaw( p.Angles.roll ) * Rotation.FromPitch( 90 ), 1, alpha );
			}
		}
		Graphics.GrabFrameTexture( "GooScene", Attributes );
		vertices.Draw( _material, Attributes );

		void Quad( Particle p, Rotation facing, float scale, float alpha )
		{
			var right = facing.Right * p.Size.x * 0.5f * scale;
			var up = facing.Up * p.Size.y * 0.5f * scale;
			vertices.Default.Color = p.Color.WithAlpha( alpha );
			vertices.AddQuad( p.Position - right + up, p.Position + right + up, p.Position + right - up, p.Position - right - up );
		}
	}

	protected override void OnDisabled()
	{
		_batch?.Delete();
		_batch = null;
	}
}
