using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	void BindShields( GameObject world, PcMeshes meshes, string name, int shared, ModelRenderer[] targets )
	{
		var tracks = ReadGroups().Find( g => g.Type == 0x5478416e );
		Require( tracks.Count == 4 && tracks.Stride == 116 );
		int p = objectOrigin + tracks.Offset;
		// TxAn 0 alone targets material 236. The next two tracks have null targets.
		Require( Big( p + 4 ) == 0 && Big( p + 88 ) == 0x070000ec && Big( p + 108 ) == 6 && Big( p + 32 ) == 0 &&
			Big( p + 116 + 88 ) == 0 && Big( p + 232 + 88 ) == 0 );
		int material = Pointer( header + 44 ) + 236 * 12;
		var parts = DetailParts( shared );
		Require( parts.Count == 1 && parts[0].Record == 1932 &&
			Pointer( Record( 1932 ) + 36 ) == material && Word( material ) == 0 );
		var frames = new Model[6];
		for ( int i = 0; i < frames.Length; i++ )
		{
			int selector = Big( p + 8 + 4 * i );
			Require( selector == 0x08000098 + i );
			int descriptor = Pointer( header + 48 ) + (selector & 0xffffff) * 16;
			Require( descriptor < Pointer( header + 20 ) && Word( descriptor ) == 0x00800080 &&
				Word( descriptor + 8 ) == 311 + i );
			frames[i] = descriptor == Pointer( material + 8 ) ? targets[0].Model :
				meshes.BuildModel( $"{name}/shield{i}", parts, Word( descriptor + 8 ) );
		}
		var track = world.AddComponent<SewerShields>();
		track.Frames = frames;
		track.Targets = targets;
		track.Rate = BitConverter.Int32BitsToSingle( Big( p + 92 ) );
		track.StartCursor = BitConverter.Int32BitsToSingle( Big( p + 96 ) );
	}
}

// One presentation clock per level, even while individual blocks are hidden.
// Renderer visibility, pose and collision remain owned by SewerBlock.
public sealed class SewerShields : Component
{
	[Property] public Model[] Frames { get; set; }
	[Property] public ModelRenderer[] Targets { get; set; }
	[Property] public float StartCursor { get; set; }
	[Property] public float Rate { get; set; }

	double pending;
	float cursor;
	int displayed = -1;

	protected override void OnEnabled()
	{
		pending = 0;
		displayed = -1;
	}

	protected override void OnUpdate() => Advance( CityWater.Elapsed( ref pending, Time.Delta ) );

	internal void Advance( double dt )
	{
		if ( dt <= 0 || Frames is not { Length: 6 } || Targets == null ) return;
		// 498F39 stores the float before wrapping. Exactly count selects the
		// null seventh descriptor at 498FFC and leaves the material untouched.
		if ( displayed < 0 ) { cursor = StartCursor; displayed = Frames.Length; }
		cursor = (float)(cursor + Rate * dt);
		if ( cursor > Frames.Length ) cursor -= Frames.Length;
		int frame = (int)cursor;
		if ( frame == Frames.Length || frame == displayed ) return;
		displayed = frame;
		foreach ( var target in Targets )
			if ( target.IsValid() ) target.Model = Frames[frame];
	}
}
