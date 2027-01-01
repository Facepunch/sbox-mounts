using System;

namespace Source1;

/// <summary>Optional CPU access to the baked probes of a mounted BSP.</summary>
[Hide]
public sealed class SourceIrradiance : Component, Component.DontExecuteOnServer
{
	internal readonly record struct Cell( BBox Bounds, Vector3Int Counts, int Offset );
	internal readonly record struct Light( Vector3 Origin, Vector3 Color, bool Directional );

	public sealed class Grid : BlobData
	{
		internal Cell[] Cells = [];
		internal Light[] Lights = [];
		internal byte[] Samples = [];

		public override void Serialize( ref Writer writer )
		{
			writer.Stream.WriteArray( Cells );
			writer.Stream.WriteArray( Lights );
			writer.Stream.WriteArray( Samples );
		}

		public override void Deserialize( ref Reader reader )
		{
			Cells = reader.Stream.ReadArray<Cell>();
			Lights = reader.Stream.ReadArray<Light>();
			Samples = reader.Stream.ReadArray<byte>();
		}
	}

	[Property, Hide] public Grid Data { get; set; }

	internal void Build( BspFile bsp, MapLightingBuilder.PreparedProbes prepared )
	{
		Data = new Grid
		{
			Cells = new Cell[bsp.leaves.Length],
			Samples = new byte[prepared.Leaves.Sum( leaf => leaf.Textures.Data.Length )],
			Lights = prepared.LightIds.Select( id =>
			{
				var light = bsp.worldLights[id];
				var sun = light.Type == BspWorldLightType.SkyLight;
				var scale = sun ? bsp.lightingStyles[light.Style] : 1 / MapLightingBuilder.IndexedLightScale( light );
				return new Light( sun ? -light.Normal : light.Origin, light.Intensity * scale, sun );
			} ).ToArray()
		};
		int offset = 0;
		foreach ( var leaf in prepared.Leaves )
		{
			Data.Cells[leaf.LeafIndex] = new Cell( leaf.Bounds, leaf.Counts, offset );
			leaf.Textures.Data.CopyTo( Data.Samples, offset );
			offset += leaf.Textures.Data.Length;
		}
	}

	// Sample the same grid as the GPU, folding direct light into the diffuse
	// cube so it can be used away from the original world-space lights.
	internal bool SampleCube( Vector3 position, Span<Vector3> cube )
	{
		if ( Data is null || GetComponent<SourceVisibility>()?.Data is not { } visibility ) return false;
		var point = WorldTransform.PointToLocal( position );
		ref readonly var cell = ref Data.Cells[visibility.FindLeafIndex( point )];
		if ( cell.Counts.x == 0 ) return false;

		Span<int> indices = stackalloc int[4];
		Span<float> strengths = stackalloc float[4];
		var uvw = (point - cell.Bounds.Mins) / cell.Bounds.Size;
		BspProbeTextureData.Sample( Data.Samples.AsSpan( cell.Offset ), cell.Counts, uvw, cube, indices, strengths );
		for ( int i = 0; i < 4; i++ )
		{
			if ( indices[i] < 0 || strengths[i] <= 0 ) continue;
			var light = Data.Lights[indices[i]];
			var direction = light.Directional ? light.Origin : (light.Origin - point).Normal;
			for ( int side = 0; side < 6; side++ )
				cube[side] += light.Color * (strengths[i] * Math.Max( 0, direction.Dot( PropLightingState.Axes[side] ) ));
		}
		return true;
	}
}
