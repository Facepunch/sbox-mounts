using Marathon.Formats;

namespace Marathon.Game;

/// <summary>
/// Draws a robot's jets: a ring of light at each nozzle and the flames that shoot out of it. How they look
/// at each moment comes from the game's own emitter programs; this feeds them the thrust and makes the
/// quads its vertex shaders would.
/// </summary>
internal sealed class EnemyJets : IDisposable
{
	const float Metre = 39.37f;
	const uint RingGlow = 0x80A5CF30, RingStreaks = 0x80A5DD9C, FlameNoise = 0x80A5CFDC, FlameShape = 0x80A69BBD, FlameCone = 0x80A5D009;

	sealed class Jet
	{
		public JetNozzle Nozzle;
		public List<TigerEmitter.Particle> Alive = [];
		public float Due;
		public Transform Point;
	}

	readonly Jet[] jets;
	readonly Texture ringGlow, ringStreaks, flameNoise, flameShape, flameCone;
	readonly Dictionary<uint, float> values = [];
	readonly Func<uint, float> named;
	readonly float born = System.Random.Shared.Float( 0, 60 );
	Drawing drawing;
	float time, size = 1, quiet;

	public EnemyJets( MarathonMount mount, EnemyKind kind )
	{
		jets = JetCatalog.Read( mount, kind ).Select( n => new Jet { Nozzle = n } ).ToArray();
		named = name => values.GetValueOrDefault( name );
		(ringGlow, ringStreaks) = (mount.LoadTexture( RingGlow ), mount.LoadTexture( RingStreaks ));
		(flameNoise, flameShape, flameCone) = (mount.LoadTexture( FlameNoise ), mount.LoadTexture( FlameShape ), mount.LoadTexture( FlameCone ));
	}

	public int Count => jets.Length;

	/// <summary>How hard the hardest jet is burning, 0 to 2.</summary>
	public float Burning { get; private set; }

	/// <param name="thrust">The clips' own values: anim_jet_thrust, anim_jet_thrust_boost, anim_jet_boot_thrust.</param>
	/// <param name="velocity">In the robot's own axes, in metres a second.</param>
	/// <param name="place">Where a bone is in the world.</param>
	public void Step( SceneWorld world, float dt, (float Main, float Boost, float Boots) thrust, Vector3 velocity, bool alive, float scale, Func<int, Transform> place )
	{
		// The game's sums for the five jets (behaviour 80A96349). It can also burn them all by speed, up to 3 m/s,
		// while "velocity_jet_thrust_active" is set; what sets that isn't decoded, so it is left out.
		float side = velocity.Length > 0.5f ? Math.Clamp( velocity.y / MathF.Max( velocity.Length, 3 ), -1, 1 ) : 0;
		float back = Math.Clamp( thrust.Boost, 0, 2 ), boots = Math.Clamp( thrust.Boots, 0, 1 );
		values[JetCatalog.Center] = Math.Clamp( Math.Clamp( thrust.Main, 0, 1 ) + thrust.Boost, 0, 2 ) * MathX.Lerp( 1, 0.6f, Ease( MathF.Abs( side ), 0.19f, 0.79f ) );
		float left = MathX.Lerp( 0.2f, 1, Ease( MathF.Max( -side, 0 ), 0, 0.5f ) ), right = MathX.Lerp( 0.2f, 1, Ease( MathF.Max( side, 0 ), 0, 0.5f ) );
		values[JetCatalog.Left] = back * left;
		values[JetCatalog.Right] = back * right;
		values[JetCatalog.BootLeft] = boots * left;
		values[JetCatalog.BootRight] = boots * right;
		values[JetCatalog.Alive] = alive ? 1 : 0;

		Burning = !alive ? 0 : MathF.Max( values[JetCatalog.Center], MathF.Max( back, boots ) );
		quiet = Burning > 0.01f ? 0 : quiet + dt;
		if ( quiet > 0.3f || jets.Length == 0 ) { Dispose(); return; }

		time += dt;
		size = scale;
		var bounds = BBox.FromPositionAndSize( place( jets[0].Nozzle.Bone ).Position, 1 );
		foreach ( var jet in jets )
		{
			var n = jet.Nozzle;
			jet.Point = place( n.Bone ).WithScale( scale ).ToWorld( new Transform( n.Position * Metre, n.Rotation ) );
			bounds = bounds.AddPoint( jet.Point.Position );
			n.Emitter.Step( born + time, named );

			for ( int i = jet.Alive.Count - 1; i >= 0; i-- )
			{
				var p = jet.Alive[i];
				p.Age += dt;
				if ( p.Dead && n.Emitter.Single ) p.Age %= p.Lifetime;
				else if ( p.Dead ) jet.Alive.RemoveAt( i );
			}
			if ( n.Emitter.Single )
			{
				if ( jet.Alive.Count == 0 ) jet.Alive.Add( n.Emitter.Spawn( named ) );
			}
			else for ( jet.Due = MathF.Min( jet.Due + dt * n.Emitter.Rate, 4 ); jet.Due >= 1; jet.Due-- ) jet.Alive.Add( n.Emitter.Spawn( named ) );
			foreach ( var p in jet.Alive ) n.Emitter.Update( p, born + time, named );
		}

		if ( !drawing.IsValid() ) drawing = new Drawing( world, this );
		drawing.Transform = new Transform( bounds.Center );
		drawing.Bounds = bounds.Grow( 2.5f * Metre * scale );
	}

	static float Ease( float x, float from, float to )
	{
		float t = Math.Clamp( (x - from) / (to - from), 0, 1 );
		return t * t * (3 - 2 * t);
	}

	public void Dispose()
	{
		drawing?.Delete();
		drawing = null;
		foreach ( var jet in jets ) { jet.Alive.Clear(); jet.Due = 0; }
	}

	sealed class Drawing : SceneCustomObject
	{
		static Material material;
		readonly EnemyJets owner;
		readonly Vertex[] quad = new Vertex[6];

		public Drawing( SceneWorld world, EnemyJets jets ) : base( world )
		{
			owner = jets;
			material ??= Material.FromShader( "shaders/marathon_jet.shader" );
			RenderLayer = SceneRenderLayer.Default;
			Flags.IsOpaque = false;
			Flags.IsTranslucent = true;
			Flags.CastShadows = false;
		}

		public override void RenderSceneObject()
		{
			if ( material is null ) return;
			var eye = Graphics.CameraPosition;
			foreach ( var jet in owner.jets )
				foreach ( var p in jet.Alive )
					if ( jet.Nozzle.Emitter.Single ) Ring( jet, p, eye ); else Flame( jet, p, eye );
		}

		/// <summary>A disc facing along the jet, squashed towards an ellipse as it is seen from the side, but never flat.</summary>
		void Ring( Jet jet, TigerEmitter.Particle p, Vector3 eye )
		{
			var (shape, look) = (p.In( 3 ), p.In( 4 ));
			if ( look.X <= 0 || look.Y <= 0 || look.Z <= 0 ) return;
			var (at, axis) = Where( jet, p );
			var view = (eye - at).Normal;
			var across = view.Cross( axis ).Normal;
			if ( across.Length < 0.5f ) across = axis.Cross( MathF.Abs( axis.z ) > 0.9f ? Vector3.Forward : Vector3.Up ).Normal;
			var along = across.Cross( view );
			float facing = MathF.Pow( MathF.Abs( axis.Dot( view ) ), 2.5f ), scale = look.Y * Metre * owner.size;
			var (sin, cos) = MathF.SinCos( shape.X );

			Vertex Corner( float x, float y )
			{
				float a = x * (facing * (shape.W - shape.Z) + shape.Z), b = y * shape.W;
				return At( at + (along * (a * cos - b * sin) + across * (a * sin + b * cos)) * scale, x, y );
			}

			var set = new RenderAttributes();
			set.Set( "JetRing", 1f );
			set.Set( "JetFirst", owner.ringGlow );
			set.Set( "JetSecond", owner.ringStreaks );
			set.Set( "JetBright", look.Z );
			set.Set( "JetErode", new Vector2( look.X, 1 ) );
			set.Set( "JetScroll", Four( p.In( 0 ) ) );
			Draw( Corner( -1, -1 ), Corner( 1, -1 ), Corner( 1, 1 ), Corner( -1, 1 ), set );
		}

		/// <summary>A strip along the jet, turned about it to face the camera. It fades when looked at end on.</summary>
		void Flame( Jet jet, TigerEmitter.Particle p, Vector3 eye )
		{
			var (length, a, b, c, d, bright) = (p.In( 5 ), p.In( 6 ), p.In( 7 ), p.In( 8 ), p.In( 9 ), p.In( 10 ).X);
			if ( d.W <= 0 || d.Z <= 0 ) return;
			var (at, axis) = Where( jet, p );
			var view = (eye - at).Normal;
			var across = view.Cross( axis ).Normal;
			float end = MathF.Abs( axis.Dot( view ) ), near = MathF.Cos( 20f.DegreeToRadian() ), clear = MathF.Cos( 30f.DegreeToRadian() );
			float fade = Math.Clamp( (end - near) / (clear - near), 0, 1 ) * Math.Clamp( d.W, 0, 1 );
			if ( fade <= 0 ) return;
			float scale = d.Z * Metre * owner.size;

			Vertex Corner( float x, float y ) => At( at + (axis * ((x + 1) * length.X) + across * (y * length.Y)) * scale, x, y );

			var set = new RenderAttributes();
			set.Set( "JetRing", 0f );
			set.Set( "JetFirst", owner.flameShape );
			set.Set( "JetSecond", owner.flameCone );
			set.Set( "JetNoise", owner.flameNoise );
			set.Set( "JetBright", bright );
			set.Set( "JetFade", fade );
			set.Set( "JetScroll", Four( p.In( 2 ) ) );
			set.Set( "JetWobble", d.Y );
			set.Set( "JetErode", new Vector2( b.Z, c.Y ) );
			set.Set( "JetSteps", new Vector3( b.X, a.Z, a.X ) );
			set.Set( "JetSlopes", new Vector3( b.Y, a.W, a.Y ) );
			set.Set( "JetStops", new Vector3( 0.2f, d.X, c.W ) );
			Draw( Corner( -1, -1 ), Corner( 1, -1 ), Corner( 1, 1 ), Corner( -1, 1 ), set );
		}

		static (Vector3 At, Vector3 Axis) Where( Jet jet, TigerEmitter.Particle p )
		{
			var (along, offset) = jet.Nozzle.Emitter.Where( p );
			return (jet.Point.PointToWorld( offset * Metre ), (jet.Point.Rotation * along).Normal);
		}

		static Vector4 Four( System.Numerics.Vector4 v ) => new( v.X, v.Y, v.Z, v.W );
		static Vertex At( Vector3 position, float x, float y ) => new() { Position = position, TexCoord0 = new Vector4( x * 0.5f + 0.5f, y * 0.5f + 0.5f, 0, 0 ), Color = Color32.White };

		void Draw( Vertex a, Vertex b, Vertex c, Vertex d, RenderAttributes set )
		{
			(quad[0], quad[1], quad[2], quad[3], quad[4], quad[5]) = (a, b, c, a, c, d);
			Graphics.Draw( quad.AsSpan(), 6, material, set, Graphics.PrimitiveType.Triangles );
		}
	}
}
