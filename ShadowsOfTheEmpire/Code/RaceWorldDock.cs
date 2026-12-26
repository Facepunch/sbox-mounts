using System;
using System.Linq;
using Sandbox;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	RaceClip RaceDock( GameObject world, PcMeshes meshes, string path )
	{
		var anim = ReadGroups().Single( x => x.Type == 0x416e696d );
		Require( anim.Stride == 64 && anim.Count == 1 );
		int clip = Payload( Big( objectOrigin + anim.Offset + 48 ), 24 );
		int descriptor = Payload( Big( clip - 4 ), 20 );
		Require( Big( descriptor - 4 ) == 0x7364636b && Big( descriptor + 16 ) == 37 &&
			Big( descriptor + 8 ) == 0x3f800000 && Big( descriptor + 12 ) == 0x43350000 );
		var motion = new Motion( 0, clip - objectOrigin, 0x7364636b, 37, 0, Big( clip + 12 ) );
		var positions = new Vector3[37];
		var angles = new Vector3[37];
		var port = new float[37];
		var starboard = new float[37];
		int link = motion.FirstLink;
		for ( int n = 4; n >= 2; --n )
		{
			int record = Payload( link, 12 );
			Require( Big( record + 4 ) == 0x01000000 + n );
			int track = Payload( Big( record - 4 ), 80 );
			Require( Big( track + 64 ) == 0x40a00000 );
			for ( int j = 0; j < 37; j++ )
			{
				float At( int field ) => Sample( motion, Big( track + field ), j );
				if ( n == 2 )
				{
					angles[j] = new( At( 68 ), At( 72 ), At( 76 ) );
					positions[j] = new Vector3( At( 92 ), At( 96 ), At( 100 ) ) * meshes.Units;
				}
				else (n == 3 ? port : starboard)[j] = At( 72 );
			}
			link = Big( record + 8 );
		}
		Require( link == 0 );
		int child( int node, int index ) => Pointer( Pointer( node + 16 ) + index * 4 );
		int pivot = Pointer( header + 24 ) + 97 * 72;
		int root = child( pivot, 0 ), body = child( root, 0 );
		Require( root == ReadRoot( 0x1000001, default ).Node && body == ReadRoot( 0x1000002, default ).Node );
		Require( NodeInfo( body ) == (20,3) );
		var anchor = new GameObject( true, "Dock ship anchor" ) { Parent = world };
		anchor.LocalPosition = Position( pivot + 56 ) * meshes.Units;
		for ( int j = 0; j < 3; ++j )
		{
			int node = j == 0 ? body : child( body, j - 1 );
			int mesh = child( node, j == 0 ? 2 : 0 );
			var piece = new GameObject( true, $"Dock sdck {j}" ) { Parent = j == 0 ? anchor : anchor.Children[0] };
			piece.LocalPosition = j == 0 ? positions[0] : Position( node + 56 ) * meshes.Units;
			piece.AddComponent<ModelRenderer>().Model = meshes.BuildModel( $"{path}/sdck{j}", DetailParts( mesh ) );
			piece.AddComponent<RaceWorldPiece>().Index = j + 111;
		}
		return new( positions, angles, port, starboard, BitConverter.Int32BitsToSingle( Big( clip + 4 ) ) );
	}
}

public sealed partial class RaceWorld
{
	CameraComponent camera;
	float savedClip, activeClip;

	void AnimateDock()
	{
		if ( !parts[14].IsValid() ) return;
		for ( int i = 111; i <= 113; ++i ) Show( i, Awake );
		if ( !Awake ) return;
		var dock = data.Dock;
		float t = (Frame - 1) / 5;
		int a = (int)t, b = Math.Min( a + 1, 36 );
		float Evaluate( float[] values ) => values[a] + (values[b] - values[a]) * (t - a);
		parts[14].LocalPosition = LevelData.Rig.Blend( dock.Positions, t );
		parts[14].LocalRotation = LevelData.Rig.Rotate( LevelData.Rig.BlendAngles( dock.Orientations, t ) );
		if ( parts[15].IsValid() ) parts[15].LocalRotation = Rotation.FromAxis( Vector3.Forward, Evaluate( dock.Port ) );
		if ( parts[16].IsValid() ) parts[16].LocalRotation = Rotation.FromAxis( Vector3.Forward, Evaluate( dock.Starboard ) );
	}

	protected override void OnPreRender()
	{
		if ( Scene.IsEditor || parts == null ) return;
		var current = Scene.Camera;
		if ( camera != current ) ReleaseView();
		if ( !current.IsValid() ) return;
		// Keep the camera-relative backdrop outside the entire DATA17 course.
		// Its unscaled radius is about 236 PC units, sector span 2732.
		if ( parts[13].IsValid() )
		{
			parts[13].WorldPosition = current.WorldPosition;
			if ( camera == null ) parts[13].LocalScale = Vector3.One * 16;
		}
		if ( camera != null ) return;
		camera = current;
		savedClip = camera.ZFar;
		activeClip = Math.Max( savedClip, 16 * 340 * PcMeshes.SwoopScale );
		if ( savedClip != activeClip ) camera.ZFar = activeClip;
	}

	void ReleaseView()
	{
		if ( camera.IsValid() && camera.ZFar == activeClip ) camera.ZFar = savedClip;
		camera = null;
	}
	protected override void OnDisabled() => ReleaseView();
}
