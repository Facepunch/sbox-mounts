using Marathon.Formats;

namespace Marathon.Game;

/// <summary>
/// The hard-light sheet an assault trooper carries in front of it, with the small square that is its weak point.
/// Shape and look are the game's; see docs/enemies.md.
/// </summary>
internal sealed class EnemyShield : IDisposable
{
	const float Metre = 39.37f;
	const uint Model = 0x80A96637, Material = 0x80A96625, EdgeColors = 0x80A96634;

	/// <summary>The bone of the shield arm that holds the sheet.</summary>
	public const int Bone = 3;

	/// <summary>The middle and half the size of the weak point, in metres in body space. From the sheet's shader.</summary>
	static readonly Vector3 Weak = new( 0.878f, -0.162f, 1.147f );
	const float WeakHalf = 0.1f;

	/// <summary>The sheet's triangles, in body space.</summary>
	static Vertex[] sheet;

	static Vertex[] Sheet( MarathonMount mount )
	{
		if ( sheet is not null ) return sheet;
		var model = GearModel.Read( mount.ReadTag( Model ) );
		var colors = mount.ReadTagData( EdgeColors );
		var found = new List<Vertex>();
		foreach ( var mesh in model.Meshes )
		{
			var part = mesh.Parts.FirstOrDefault( p => p.Material == Material && p.IsOverlay );
			if ( part.IndexCount == 0 ) continue;
			var (places, uvs, indices) = (mount.ReadTagData( mesh.VertexBuffers[0] ), mount.ReadTagData( mesh.VertexBuffers[1] ), mount.ReadTagData( mesh.IndexBuffer ));
			foreach ( var i in GearModelLoader.Triangles( indices, BufferHeader.Is32Bit( mount.ReadTag( mesh.IndexBuffer ) ), part ) )
			{
				var v = GearModelLoader.ReadVertex( model, places, uvs, i );
				// The list of colours stops early; every vertex past its end has the last one.
				float edge = colors is { Length: >= 4 } ? colors[Math.Min( i, colors.Length / 4 - 1 ) * 4] / 255f : 0;
				found.Add( new Vertex { Position = v.Position, Normal = v.Normal, TexCoord0 = new Vector4( v.TexCoord.x, v.TexCoord.y, edge, 0 ), TexCoord1 = new Vector4( v.Position / Metre - Weak, 0 ), Color = Color32.White } );
			}
		}
		return sheet = [.. found];
	}

	/// <summary>The sheet and its weak point as boxes, in the space of the bone that holds them.</summary>
	public static (BBox Sheet, BBox Weak) Boxes( MarathonMount mount, TigerSkeleton skeleton )
	{
		var whole = BBox.FromPoints( Sheet( mount ).Select( v => v.Position ) );
		// The square stands a little proud on both sides, so that a bullet meets it first.
		var weak = new BBox( (Weak - WeakHalf) * Metre, (Weak + WeakHalf) * Metre );
		weak.Mins.x = whole.Mins.x - 0.5f;
		weak.Maxs.x = whole.Maxs.x + 0.5f;
		return (Held( whole ), Held( weak ));

		BBox Held( BBox b ) => BBox.FromPoints( [ToBone( skeleton, b.Mins ), ToBone( skeleton, b.Maxs )] );
	}

	static Vector3 ToBone( TigerSkeleton s, Vector3 at ) => s.ModelRotation[Bone].Inverse * (at - s.ModelPosition[Bone] * Metre);

	readonly Vertex[] rest, now;
	readonly Texture[] textures;
	readonly float born = System.Random.Shared.Float( 0, 60 );
	Drawing drawing;
	float formed = 1, time, alarm;

	/// <summary>Turns it red for a moment.</summary>
	public void Flash() => alarm = 1;

	public EnemyShield( MarathonMount mount, TigerSkeleton skeleton )
	{
		var turn = skeleton.ModelRotation[Bone].Inverse;
		rest = Sheet( mount ).Select( v => v with { Position = ToBone( skeleton, v.Position ), Normal = turn * v.Normal } ).ToArray();
		now = [.. rest];
		textures = new uint[] { 0x80A5CEBE, 0x80A5CEC1, 0x80A684B2, 0x80A5CF32, 0x80A5CEEE, 0x80A5CFD9 }.Select( mount.LoadTexture ).ToArray();
	}

	static readonly string[] Slots = ["ShieldWarp", "ShieldPattern", "ShieldStripes", "ShieldGrain", "ShieldPatches", "ShieldWear"];

	/// <param name="up">Whether it stands; it dissolves when it doesn't.</param>
	/// <param name="bone">Where the bone that holds it is in the world.</param>
	public void Step( SceneWorld world, float dt, bool up, Transform bone )
	{
		alarm = MathF.Max( 0, alarm - dt * 5 );
		formed = MathX.Approach( formed, up ? 1 : 0, dt * 3 );
		if ( formed <= 0 || rest.Length == 0 ) { Dispose(); return; }
		time += dt;

		var bounds = BBox.FromPositionAndSize( bone.PointToWorld( rest[0].Position ), 1 );
		for ( int i = 0; i < rest.Length; i++ )
		{
			now[i].Position = bone.PointToWorld( rest[i].Position );
			now[i].Normal = bone.Rotation * rest[i].Normal;
			bounds = bounds.AddPoint( now[i].Position );
		}

		if ( !drawing.IsValid() ) drawing = new Drawing( world, this );
		drawing.Transform = new Transform( bounds.Center );
		drawing.Bounds = bounds;
	}

	/// <summary>The game's own curve from "Formed" to how much of the sheet is eaten away.</summary>
	static float Gone( float x ) =>
		MathX.Lerp( -0.1f, 1, x < 0.840807f ? (-0.844137f * x + 0.237195f) * x * x + 1 : ((-74.278046f * x + 181.64886f) * x - 149.32043f) * x + 41.949753f );

	public void Dispose()
	{
		drawing?.Delete();
		drawing = null;
	}

	sealed class Drawing : SceneCustomObject
	{
		static Material material;
		readonly EnemyShield owner;

		public Drawing( SceneWorld world, EnemyShield shield ) : base( world )
		{
			owner = shield;
			material ??= Sandbox.Material.FromShader( "shaders/marathon_shield.shader" );
			RenderLayer = SceneRenderLayer.Default;
			Flags.IsOpaque = false;
			Flags.IsTranslucent = true;
			Flags.CastShadows = false;
		}

		public override void RenderSceneObject()
		{
			if ( material is null ) return;
			var set = new RenderAttributes();
			for ( int i = 0; i < Slots.Length; i++ ) set.Set( Slots[i], owner.textures[i] );
			set.Set( "ShieldEye", Graphics.CameraPosition );
			set.Set( "ShieldTime", owner.born + owner.time );
			set.Set( "ShieldAlarm", owner.alarm );
			// Past a half gone the pattern alone can still beat 1, so the last of it is pushed out.
			set.Set( "ShieldGone", Gone( owner.formed ) + MathF.Max( 0, 0.5f - owner.formed ) * 2 );
			Graphics.GrabFrameTexture( "ShieldBehind", set, Graphics.DownsampleMethod.None );
			Graphics.Draw( owner.now.AsSpan(), owner.now.Length, material, set, Graphics.PrimitiveType.Triangles );
		}
	}
}
