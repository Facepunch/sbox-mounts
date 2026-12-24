using System.Runtime.InteropServices;
using CrazyTaxi.Formats;

namespace CrazyTaxi.Resource;

/// <summary>
/// The game's space to the engine's. The game is right-handed with +Y up (checked in the engine: with a mirror, the KFC,
/// MOTEL and STORE signs read backwards and the Arcade start's downhill turn goes the wrong way). The engine is
/// +X forward, +Y left, +Z up, in inches: game (x, y, z) is engine (-z, -x, y), a rotation. The stored triangle order
/// turns clockwise seen from the front there, so the builder swaps two corners for the engine's counter-clockwise.
/// </summary>
static class Conv
{
	/// <summary>
	/// Inches per game unit, so the game's people stand 72 in (a player's height). Measured from the game's own figures:
	/// the 31 customers (MP_YH_psg*) are built of parts along bones, and their shin + thigh + hip + chest lengths plus
	/// the head's height have a median of 18.96 units. 72 / 18.96 = 3.797 (a unit is about 9.6 cm).
	/// </summary>
	public const float Scale = 72f / 18.96f;

	public static Vector3 Position( Vector3 p ) => new Vector3( -p.z, -p.x, p.y ) * Scale;
	/// <summary>Back from the engine's position to the game's.</summary>
	public static Vector3 Game( Vector3 p ) => new Vector3( -p.y, p.z, -p.x ) / Scale;
	public static Vector3 Direction( Vector3 d ) => new Vector3( -d.z, -d.x, d.y );

	/// <summary>A heading (16-bit turn) as the way it faces: the game's vehicles look along +Z, turned about +Y.</summary>
	public static Vector3 Facing( int heading )
	{
		float y = (heading & 0xFFFF) * MathF.PI * 2 / 65536f;
		return Direction( new Vector3( MathF.Sin( y ), 0, MathF.Cos( y ) ) );
	}

	/// <summary>The rotation of a model that looks along the game's +Z (the engine's -X) when it faces a direction.</summary>
	public static Rotation Towards( Vector3 facing ) => Rotation.LookAt( -facing.Normal, Vector3.Up );

	/// <summary>
	/// A placed object's turn, as the game's prop constructor builds it (FUN_00525280): D3DXMatrixRotationX by the
	/// type's tilt, then D3DXMatrixRotationY by the heading (row vectors, so the tilt first), each angle a 16-bit turn
	/// (65536 to 360 degrees). Carried into engine space.
	/// </summary>
	public static Rotation ObjectRotation( int heading, int tilt )
	{
		float y = (heading & 0xFFFF) * MathF.PI * 2 / 65536f, x = (tilt & 0xFFFF) * MathF.PI * 2 / 65536f;
		Vector3 Turn( Vector3 v )
		{
			// D3DX RotationX, then RotationY, on a row vector
			var t = new Vector3( v.x, v.y * MathF.Cos( x ) - v.z * MathF.Sin( x ), v.y * MathF.Sin( x ) + v.z * MathF.Cos( x ) );
			return new Vector3( t.x * MathF.Cos( y ) + t.z * MathF.Sin( y ), t.y, -t.x * MathF.Sin( y ) + t.z * MathF.Cos( y ) );
		}
		// Engine forward (+X) is game -Z, engine up (+Z) is game +Y
		return Rotation.LookAt( Direction( Turn( new Vector3( 0, 0, -1 ) ) ), Direction( Turn( new Vector3( 0, 1, 0 ) ) ) );
	}
}

[StructLayout( LayoutKind.Sequential )]
struct CtVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord( 0 )] public Vector2 Uv;
	[VertexLayout.Color] public Color32 Color;

	public CtVertex( DcVertex v, Vector4 tangent )
	{
		Position = Conv.Position( v.Position );
		Normal = Conv.Direction( v.Normal ).Normal;
		Tangent = tangent;
		Uv = v.Uv;
		Color = new Color32( (byte)(v.Color >> 16), (byte)(v.Color >> 8), (byte)v.Color, (byte)(v.Color >> 24) );
	}
}

enum Collision { None, Mesh, Hull }

static class ModelFactory
{
	/// <summary>
	/// A model of the game as an engine model: one mesh per material, each triangle with two corners swapped (see
	/// <see cref="Conv"/>); both-sided strips draw both faces through their material.
	/// </summary>
	public static Model Build( CrazyTaxiMount host, DcModel model, TextureSet set, string name, Collision collision, bool solid = false ) => Build( host, [(model, solid)], set, name, collision );

	/// <summary>
	/// The same of several in one. With solids of its own it's as heavy as it says and made of what it says.
	/// <paramref name="cores"/> draws the opaque middle of a see-through picture on its own (<see cref="CrazyTaxiMount.CoreFor"/>).
	/// </summary>
	public static Model Build( CrazyTaxiMount host, List<(DcModel Model, bool Solid)> parts, TextureSet set, string name, Collision collision,
		List<List<Vector3>> solids = null, float mass = 0, string surface = null, bool cores = false )
	{
		var groups = new Dictionary<Material, (List<CtVertex> V, List<int> I)>();
		var solidPoints = new List<Vector3>();
		var solidIndices = new List<int>();
		foreach ( var (model, solid) in parts )
			foreach ( var mesh in model.Meshes )
			{
				foreach ( var (a, b, c, doubleSided) in mesh.Triangles )
				{
					if ( cores && host.CoreFor( set, mesh, doubleSided, solid ) is { } core )
					{
						if ( !groups.TryGetValue( core, out var under ) ) groups[core] = under = (new List<CtVertex>(), new List<int>());
						Add( under, a, b, c );
					}
					var material = host.MaterialFor( set, mesh, doubleSided, solid );
					if ( !groups.TryGetValue( material, out var g ) ) groups[material] = g = (new List<CtVertex>(), new List<int>());
					var (pa, pb, pc) = Add( g, a, b, c );

					if ( collision == Collision.Mesh && mesh.ListType == 0 )
					{
						int s = solidPoints.Count;
						solidPoints.Add( pa ); solidPoints.Add( pb ); solidPoints.Add( pc );
						solidIndices.Add( s ); solidIndices.Add( s + 1 ); solidIndices.Add( s + 2 );
					}
					else if ( collision == Collision.Hull ) { solidPoints.Add( pa ); solidPoints.Add( pb ); solidPoints.Add( pc ); }
				}
			}

		var builder = Model.Builder.WithName( name );
		var all = new List<Vector3>();
		foreach ( var (material, g) in groups )
		{
			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer( g.V.Count, g.V );
			mesh.CreateIndexBuffer( g.I.Count, g.I );
			mesh.Bounds = BBox.FromPoints( g.V.Select( v => v.Position ) );
			builder.AddMesh( mesh );
			all.AddRange( g.V.Select( v => v.Position ) );
		}
		if ( collision == Collision.Mesh && solidIndices.Count > 0 ) builder.AddCollisionMesh( solidPoints, solidIndices );
		if ( collision == Collision.Hull && solidPoints.Count >= 4 ) builder.AddCollisionHull( Outermost( solidPoints ) );
		foreach ( var points in solids ?? [] )
			if ( points.Count >= 4 ) builder.AddCollisionHull( Outermost( points ) );
		if ( mass > 0 ) builder.WithMass( mass );
		if ( surface is not null ) builder.WithSurface( surface );
		return builder.Create();
	}

	static (Vector3, Vector3, Vector3) Add( (List<CtVertex> V, List<int> I) g, DcVertex a, DcVertex b, DcVertex c )
	{
		var pa = Conv.Position( a.Position );
		var pb = Conv.Position( c.Position );
		var pc = Conv.Position( b.Position );
		var tangent = Tangent( pa, pb, pc, a.Uv, c.Uv, b.Uv );
		int start = g.V.Count;
		g.V.Add( new CtVertex( a, tangent ) );
		g.V.Add( new CtVertex( c, tangent ) );
		g.V.Add( new CtVertex( b, tangent ) );
		g.I.Add( start ); g.I.Add( start + 1 ); g.I.Add( start + 2 );
		return (pa, pb, pc);
	}

	/// <summary>
	/// The points of a shape that stick out furthest, looking from its six sides and then from all round. The engine drops a
	/// hull of more than 255 half-edges without a word, and one of 42 corners never has more than 240.
	/// </summary>
	internal static List<Vector3> Outermost( List<Vector3> points )
	{
		const int most = 42, around = 128;
		var all = points.Distinct().ToList();
		if ( all.Count <= most ) return all;
		var directions = new List<Vector3> { Vector3.Forward, Vector3.Backward, Vector3.Left, Vector3.Right, Vector3.Up, Vector3.Down };
		// Coarse to fine, so that it's even wherever it stops
		for ( int count = 16; count <= around; count *= 2 )
			for ( int i = 0; i < count; i++ )
			{
				float z = 1 - 2 * (i + 0.5f) / count, turn = i * 2.3999632f, r = MathF.Sqrt( 1 - z * z );
				directions.Add( new Vector3( r * MathF.Cos( turn ), r * MathF.Sin( turn ), z ) );
			}
		var kept = new HashSet<Vector3>();
		foreach ( var d in directions )
		{
			if ( kept.Count >= most ) break;
			kept.Add( all.MaxBy( p => Vector3.Dot( p, d ) ) );
		}
		return kept.ToList();
	}

	static Vector4 Tangent( Vector3 a, Vector3 b, Vector3 c, Vector2 ta, Vector2 tb, Vector2 tc )
	{
		var e1 = b - a; var e2 = c - a;
		float du1 = tb.x - ta.x, dv1 = tb.y - ta.y, du2 = tc.x - ta.x, dv2 = tc.y - ta.y;
		float det = du1 * dv2 - du2 * dv1;
		if ( MathF.Abs( det ) < 1e-8f ) return new Vector4( 1, 0, 0, 1 );
		var t = (e1 * dv2 - e2 * dv1) / det;
		return t.Length < 1e-8f ? new Vector4( 1, 0, 0, 1 ) : new Vector4( t.Normal, 1 );
	}
}

/// <summary>
/// A texture of a table: decoded from PVR texture memory to RGBA, top level only. No mip chain: thin cut-outs (road
/// lines, railings) keep their full alpha at any distance and grazing surfaces stay sharp; the engine's anti-aliasing
/// takes the distant shimmer.
/// </summary>
sealed class PvrTextureLoader( TextureSet set, int index ) : ResourceLoader<CrazyTaxiMount>
{
	protected override object Load()
	{
		var d = Host.Decoded( set, index ) ?? throw new InvalidDataException( $"Texture {index} of {set} has no data" );
		return Texture.Create( d.Width, d.Height, ImageFormat.RGBA8888 )
			.WithName( Path )
			.WithData( d.Rgba )
			.Finish();
	}
}

/// <summary>A model of polDC0 (file 0, common) or a stage's polDC (1-3), by its offset in the file.</summary>
sealed class PolModelLoader( int file, int offset ) : ResourceLoader<CrazyTaxiMount>
{
	protected override object Load()
	{
		var model = DcModel.Read( Host.PolFile( file ), offset );
		return ModelFactory.Build( Host, model, (TextureSet)file, Path, Collision.Hull, CrazyTaxiMount.IsSolid( file, offset ) );
	}
}

/// <summary>A driver's taxi with them in it, standing on its wheels and looking along +X.</summary>
sealed class TaxiLoader( int taxi ) : ResourceLoader<CrazyTaxiMount>
{
	protected override object Load()
	{
		var parts = new List<(DcModel Model, bool Solid)>();
		// The game's vehicles look along +Z, which is the engine's -X: turned about
		var turned = Figures.Pose.TurnY( MathF.PI );
		foreach ( var (address, at) in new Taxis( Host.Exe, new Figures( Host.Exe, Host.MotionFile() ) ).Parts( taxi ) )
		{
			int offset = (int)(address - GameExe.CommonPolBase);
			var pose = at.On( turned );
			DcVertex Put( DcVertex v ) => v with { Position = pose.At + pose.Turn( v.Position ), Normal = pose.Turn( v.Normal ) };
			var model = DcModel.Read( Host.PolFile( 0 ), offset );
			foreach ( var mesh in model.Meshes ) mesh.Triangles = mesh.Triangles.Select( t => (Put( t.A ), Put( t.B ), Put( t.C ), t.DoubleSided) ).ToList();
			parts.Add( (model, CrazyTaxiMount.IsSolid( 0, offset )) );
		}
		float low = parts.Min( p => p.Model.Meshes.SelectMany( m => m.Triangles ).Min( t => MathF.Min( t.A.Position.y, MathF.Min( t.B.Position.y, t.C.Position.y ) ) ) );
		DcVertex Up( DcVertex v ) => v with { Position = v.Position - new Vector3( 0, low, 0 ) };
		foreach ( var mesh in parts.SelectMany( p => p.Model.Meshes ) ) mesh.Triangles = mesh.Triangles.Select( t => (Up( t.A ), Up( t.B ), Up( t.C ), t.DoubleSided) ).ToList();

		// The body in slices; the wheels, what else turns, and the driver as one each
		int bodies = Taxis.Bodies( taxi ), driver = Taxis.Driver;
		var solids = Solids.Body( parts.Take( bodies ).SelectMany( p => Solids.Triangles( p.Model ) ).ToList(), Taxis.IsBike( taxi ) ? 10 : 16, Taxis.IsBike( taxi ) ? 0.3f : 0.14f, !Taxis.IsBike( taxi ) );
		solids.AddRange( parts.Skip( bodies ).Take( driver - bodies ).Select( p => Solids.Points( Solids.Triangles( p.Model ) ) ) );
		solids.AddRange( parts.Skip( driver ).Select( p => Solids.Points( Solids.Triangles( p.Model ) ) ) );
		return ModelFactory.Build( Host, parts, TextureSet.Common, Path, Collision.None, solids, Taxis.IsBike( taxi ) ? 150 : 1500, "metal" );
	}
}

/// <summary>One of a stage's world pieces (an entry of Binc1-3.afs), placed in world space already.</summary>
sealed class WorldPieceLoader( int stage, int index ) : ResourceLoader<CrazyTaxiMount>
{
	protected override object Load()
	{
		var afs = Host.Binc( stage );
		var (o, size) = afs.Entries[index];
		var model = DcModel.Read( afs.Data.AsSpan( o, size ), 0 );
		// Drawn only: the maps collide as the game does (CollisionLoader)
		return ModelFactory.Build( Host, [(model, false)], (TextureSet)stage, Path, Collision.None, cores: true );
	}
}

/// <summary>
/// A shadow volume: only its faces, drawn into the stencil (crazytaxi_volume.shader). The game wound its places' volumes
/// either way round and lists those that are inside out (FUN_00409C00); here each is turned to face outwards.
/// The game's reach ten units into the ground, for uneven ones; a shallow one stays within a floor two units thick.
/// </summary>
sealed class VolumeLoader( uint address, int stage, bool place, bool shallow ) : ResourceLoader<CrazyTaxiMount>
{
	protected override object Load()
	{
		bool own = address >= GameExe.StagePolBase;
		var model = DcModel.Read( Host.PolFile( own ? stage : 0 ), (int)(address - (own ? GameExe.StagePolBase : GameExe.CommonPolBase)) );
		var vertices = new List<CtVertex>();
		foreach ( var (a, b, c, _) in model.Meshes.SelectMany( m => m.Triangles ) )
			foreach ( var v in new[] { a, c, b } )
				vertices.Add( new CtVertex( shallow ? v with { Position = v.Position.WithY( MathF.Max( v.Position.y, -1.5f ) ) } : v, new Vector4( 1, 0, 0, 1 ) ) );

		float volume = 0;
		for ( int i = 0; i < vertices.Count; i += 3 )
			volume += Vector3.Dot( vertices[i].Position, Vector3.Cross( vertices[i + 1].Position, vertices[i + 2].Position ) );
		if ( volume < 0 )
			for ( int i = 0; i < vertices.Count; i += 3 ) (vertices[i + 1], vertices[i + 2]) = (vertices[i + 2], vertices[i + 1]);

		var material = Material.Create( $"{Path}.vmat", "shaders/crazytaxi/crazytaxi_volume.shader" );
		if ( place ) material.SetFeature( "F_BEHIND", 1 );
		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer( vertices.Count, vertices );
		mesh.CreateIndexBuffer( vertices.Count, Enumerable.Range( 0, vertices.Count ).ToList() );
		mesh.Bounds = BBox.FromPoints( vertices.Select( v => v.Position ) );
		return Model.Builder.WithName( Path ).AddMesh( mesh ).Create();
	}
}

/// <summary>What darkens the screen where the shadow volumes were counted (crazytaxi_shade.shader).</summary>
sealed class ShadeMaterialLoader : ResourceLoader<CrazyTaxiMount>
{
	protected override object Load() => Material.Create( Path, "shaders/crazytaxi/crazytaxi_shade.shader" );
}
