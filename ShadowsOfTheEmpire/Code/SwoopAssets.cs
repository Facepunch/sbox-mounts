using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed class SwoopAssets : ResourceLoader<GameMount>
{
	internal const string NameBase = "models/vehicles/swoop";
	internal const string PathName = "mount://sote/" + NameBase + ".vmdl";
	readonly List<Resource> resources = new();
	internal Model Hull;
	internal Model[] Explosion;
	internal LevelData.SwoopRig Rider;
	internal static SwoopAssets Current()
	{
		if ( Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( PathName ) is not SwoopAssets bank || bank.IsShutdown ) return null;
		if ( bank.Hull == null ) Model.Load( PathName );
		return bank.Hull == null ? null : bank;
	}

	protected override object Load()
	{
		if ( IsShutdown || Hull != null ) return Hull;
		using var data = Host.OpenData( "DATA17.DLL" );
		using var exe = Host.OpenData( "Shadows.exe" );
		var level = LevelData.Read( data );
		var staged = new List<Resource>();
		var meshes = new PcMeshes( level, new PcPictures( exe ), "sote/vehicles/swoop", staged );
		var bike = level.ReadSwoop( meshes );
		Explosion = level.ExplosionFrames( meshes, "sote/vehicles/swoop", 21, 8, 1033 );
		(Hull, Rider) = bike;
		resources.AddRange( staged );
		return Hull;
	}

	protected override void Shutdown()
	{
		Hull = null;
		Explosion = null;
		Rider = null;
		resources.Clear();
		base.Shutdown();
	}
}

internal sealed partial class LevelData
{
	// 406130 reads the Bike tracks at half-frame intervals. Interpolate
	// the local channels before composing them through the hierarchy.
	internal sealed class SwoopRig( Basis basis, Vector3[] offsets, float[] sizes, Vector3[] keys )
	{
		readonly Basis[] neutral = new Basis[18];
		internal Basis Neutral( int joint ) => neutral[joint];

		internal void SamplePose( float frame, System.Span<Basis> joints )
		{
			float key = System.Math.Clamp( (frame-1)*2, 0, 8 );
			int a = (int)key, b = System.Math.Min( a+1, 8 );
			System.ReadOnlySpan<int> parents = [-1,0,1,2,3,1,5,6,1,8,9,10,11,9,13,14,9,16];
			for ( int i = 0; i < joints.Length; i++ )
			{
				var angles = Rig.BlendAngles( keys[a*18+i], keys[b*18+i], key-a );
				var r = Rig.Rotate( angles );
				var size = sizes[i];
				var local = new Basis( r.Forward*size, r.Left*size, r.Up*size, offsets[i] );
				joints[i] = (i == 0 ? basis : joints[parents[i]]).Compose( local );
			}
		}

		internal void Initialize() => SamplePose( 1.5f, neutral );
	}

	internal (Model, SwoopRig) ReadSwoop( PcMeshes meshes )
	{
		var bikes = ReadGroups().Single( x => x.Type == 0x42696b65 );
		Require( bikes.Count == 11 && bikes.Stride == 328 );
		int p = objectOrigin + bikes.Offset;
		Require( Big( p+220 ) == 1 && Big( p+244 ) == 0x1000014 && Big( p+256 ) == 0x1000015 );
		int root = ReadRoot( Big( p+244 ), default ).Node;
		int scaled = Pointer( Pointer( root+16 ) );
		Require( NodeInfo( scaled ) == (24,2) );
		int list = Pointer( scaled+16 );
		Require( Pointer( list ) == root+72 );
		var parts = DetailParts( Pointer( list+4 ) );
		Require( parts.Select( x => x.Record ).SequenceEqual( Enumerable.Range( 1011,14 ) ) );
		float scale = Position( scaled+20 ).x;
		Require( scale == 0.0625f );
		Require( meshes.Units == PcMeshes.SwoopScale );
		var basis = new Basis( -Vector3.Left*scale, Vector3.Forward*scale, Vector3.Up*scale, default );
		// The Bike descriptor has a nine samples from frame 1 through 5.
		int motion = Payload( Big( p+312 ), 24 );
		int clip = Payload( Big( motion-4 ), 20 );
		Require( Big( clip-4 ) == bikes.Type && Big( clip+16 ) == 9 && Big( clip+12 ) == 0x40a00000 );
		var sequence = new Motion( 0, motion-objectOrigin, bikes.Type, 9, 0, Big( motion+12 ) );
		var tracks = ReadTracks( sequence ).OrderBy( t => t.Node ).ToArray();
		Require( tracks.Length == 18 );
		var keys = new Vector3[9*18];
		var offsets = new Vector3[18];
		var sizes = new float[18];
		for ( int i = 0; i < 18; ++i )
		{
			var track = tracks[i];
			Require( track.Node == i+21 && Big( Payload( track.Offset,116 )+64 ) == 0x3f000000 );
			int node = root + 72*(i+1);
			offsets[i] = Position( node+56 );
			sizes[i] = Position( node+20 ).Length;
			for ( int f = 0; f < 9; f++ )
				keys[f*18+i] = new Vector3( Sample( sequence, track.A, f ) + (i == 0 ? 180 : 0),
					Sample( sequence, track.B, f ), Sample( sequence, track.C, f ) );
		}
		var hull = meshes.BuildModel( "sote/swoop/pilot", parts.Select( part => new Part( part.Record, basis.Compose( part.Matrix ) ) ) );
		var rider = new SwoopRig( basis, offsets, sizes, keys );
		rider.Initialize();
		return (hull,rider);
	}
}
