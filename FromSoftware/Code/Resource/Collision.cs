namespace FromSoftware;

/// <summary>The invisible collision of a piece of a map.</summary>
class CollisionLoader( string dataFile, Bnd3.Entry entry ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var builder = Model.Builder.WithName( Path );
		if ( HavokCollision.Read( Host.ReadSplit( dataFile, entry ) ).FirstOrDefault( x => x.Indices.Count > 0 ) is not { } body ) return builder.Create();
		var (vertices, indices, kinds) = (body.Vertices, body.Indices, body.Kinds);

		// Each triangle has the surface it sounds and splinters like
		var names = kinds.Select( SurfaceOf ).Distinct().ToList();
		foreach ( var name in names ) builder.AddSurface( Surface.FindByName( name ) );
		builder.AddCollisionMesh( vertices, indices, [.. kinds.Select( x => (byte)names.IndexOf( SurfaceOf( x ) ) )] );
		builder.AddTraceMesh( vertices, indices );
		var model = builder.Create();
		GroundMap.Keep( model, new GroundMap( [.. vertices], [.. indices], [.. kinds] ) );
		return model;
	}

	/// <summary>The engine's surface for a number of the game's table of ground materials.</summary>
	static string SurfaceOf( byte kind ) => kind switch
	{
		3 or 6 or 10 or 23 or 24 => "dirt",
		4 => "wood",
		5 => "grass",
		9 => "metal",
		14 => "ceramic",
		28 => "fabric",
		_ => "default"
	};
}
