using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Builds the model of a piece of grass.
/// </summary>
public sealed class GrassLoader( ArchiveEntry entry ) : ModelLoader( entry )
{
	protected internal override Material MaterialFor(SurfaceMaterial surface ) => Host.MaterialFor( WorldMaterials.DescribeGrass( Host, surface ) );

	/// <summary>It's how much the wind moves them.</summary>
	protected override bool UsesVertexAlpha( SurfaceMaterial surface ) => true;

	/// <summary>The path of the model.</summary>
	/// <param name="path">The path of its NIF.</param>
	public static string ModelPath( string path ) => $"grass/{path}";
}

/// <summary>
/// Pieces of grass that have the same model.
/// </summary>
/// <param name="Model">The path of the model.</param>
/// <param name="WavePeriod">How slow they wave.</param>
/// <param name="Places">Where they are.</param>
sealed record GrassPatch( string Model, float WavePeriod, GrassPlace[] Places );

/// <summary>
/// Where a piece of grass is.
/// </summary>
/// <param name="Place">Where it is.</param>
/// <param name="Brightness">What its color is multiplied by, in gamma space.</param>
readonly record struct GrassPlace( Transform Place, float Brightness );

/// <summary>
/// Works out where grass grows.
/// </summary>
static class GrassPlanter
{
	/// <summary>How far apart grass can be, in the game's units.</summary>
	const float Spacing = 20;

	const int Squares = (int)(CellIndex.Size / Spacing);

	/// <summary>
	/// The grass of a cell, around its south west corner. Can be done on any thread.
	/// </summary>
	/// <param name="host">The game.</param>
	/// <param name="land">The cell's land.</param>
	/// <param name="cell">Where it is.</param>
	/// <param name="water">The height of its water, or null if there is none.</param>
	/// <param name="hidden">A bit for each quadrant to leave out.</param>
	public static List<GrassPatch> Plant( CreationMount host, Landscape land, CellIndex cell, float? water, int hidden )
	{
		var places = new Dictionary<uint, List<GrassPlace>>();
		// Everyone should see the same grass.
		var random = new Random( HashCode( cell ) );

		for ( int quadrant = 0; quadrant < Landscape.Quadrants; quadrant++ )
		{
			if ( (hidden >> quadrant & 1) != 0 )
				continue;
			var layers = land.Layers[quadrant];
			var (row, column) = Landscape.QuadrantOrigin( quadrant );
			var origin = new Vector2( column, row ) * Landscape.Spacing;
			for ( int layer = 0; layer < Math.Min( layers.Count, WorldMaterials.MaxLandLayers ); layer++ )
			{
				if ( !host.LoadOrder.LandTextures.TryGetValue( layers[layer].Texture, out var texture ) )
					continue;
				foreach ( var id in texture.Grasses )
				{
					if ( host.LoadOrder.Grasses.TryGetValue( id, out var form ) )
						Plant( host, land, layers, layer, origin, water, form, random, places, id );
				}
			}
		}

		return places.GroupBy( x => (host.LoadOrder.Grasses[x.Key].Model, host.LoadOrder.Grasses[x.Key].WavePeriod) )
			.Select( x => new GrassPatch( GrassLoader.ModelPath( x.Key.Model ), x.Key.WavePeriod, x.SelectMany( y => y.Value ).ToArray() ) )
			.ToList();
	}

	static int HashCode( CellIndex cell ) => unchecked(cell.X * 73856093 ^ cell.Y * 19349663);

	static void Plant( CreationMount host, Landscape land, IReadOnlyList<LandLayer> layers, int layer, Vector2 origin, float? water, GrassForm form,
		Random random, Dictionary<uint, List<GrassPlace>> places, uint id )
	{
		const int squares = Squares / 2;
		Span<float> weights = stackalloc float[WorldMaterials.MaxLandLayers];
		int tries = squares * squares * form.Density / 100;
		for ( int i = 0; i < tries; i++ )
		{
			var position = origin + new Vector2( random.NextSingle(), random.NextSingle() ) * (CellIndex.Size / 2);
			float turn = random.NextSingle() * 360, size = random.NextSingle() * 2 - 1, chance = random.NextSingle(), shade = random.NextSingle();

			// There's less of it where there's less of what it grows on.
			var local = (position - origin) / Landscape.Spacing;
			int vertex = (int)MathF.Round( local.y ) * Landscape.QuadrantSize + (int)MathF.Round( local.x );
			weights.Clear();
			Landscape.Weigh( layers, vertex, weights );
			if ( chance > weights[layer] )
				continue;

			float height = land.HeightAt( position.x, position.y );
			var normal = land.NormalAt( (int)MathF.Round( position.y / Landscape.Spacing ), (int)MathF.Round( position.x / Landscape.Spacing ) );
			float slope = MathF.Acos( Math.Clamp( normal.z, -1, 1 ) ).RadianToDegree();
			if ( slope < form.MinSlope || slope > form.MaxSlope || !form.GrowsAt( height, water ) )
				continue;

			float tall = 1 + size * form.HeightRange;
			var scale = (form.Flags & GrassForm.GrassFlags.UniformScaling) != 0 ? new Vector3( tall ) : new Vector3( 1, 1, tall );
			var rotation = Rotation.FromYaw( turn );
			if ( (form.Flags & GrassForm.GrassFlags.FitToSlope) != 0 )
				rotation = Rotation.FromToRotation( Vector3.Up, Units.ToDirection( normal ) ) * rotation;

			if ( !places.TryGetValue( id, out var list ) )
				places[id] = list = [];
			var place = new Transform( host.Units.ToPosition( new Vector3( position.x, position.y, height ) ), rotation, scale );
			list.Add( new GrassPlace( place, 1 - shade * form.ColorRange ) );
		}
	}
}
