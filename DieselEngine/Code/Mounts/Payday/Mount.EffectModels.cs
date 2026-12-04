namespace Diesel;

public sealed partial class PaydayMount
{
	readonly Dictionary<string, Model> effectModels = [];

	internal Model EffectModel( XmlNode visual )
	{
		string path = visual.Attribute( "model" ), objectName = visual.Attribute( "object" );
		string config = visual.Attribute( "material_config" );
		string key = $"{path}:{objectName}:{config}";
		if ( effectModels.TryGetValue( key, out var cached ) ) return cached;
		var file = new ModelFile( Database.Find( "model", path )
			?? throw new InvalidDataException( $"Missing effect model {path}" ) );
		var parts = file.ReadGeometry( new HashSet<ulong> { IdString.Hash( objectName ) }, IdString.Hash( objectName ) ).ToArray();
		if ( parts.Length == 0 ) throw new InvalidDataException( $"Missing effect model object {path}/{objectName}" );
		var builder = Model.Builder.WithName( $"payday-effect-model-{IdString.Hash( key ):x16}" );
		foreach ( var part in parts )
		foreach ( var draw in part.Draws )
		{
			var material = RuntimeMaterials.Resolve( config, draw.Material );
			if ( material is null || draw.Count == 0 ) continue;
			var vertices = new Vertex[draw.Count];
			for ( int i = 0; i < draw.Count; i++ )
			{
				int index = part.Indices[draw.Start + i];
				var normal = part.Normals[index].Normal;
				var tangent = Vector3.Cross( Math.Abs( normal.z ) < .9f ? Vector3.Up : Vector3.Forward, normal ).Normal;
				var color = part.Colors[index];
				vertices[i] = new Vertex( part.Positions[index], normal, tangent, part.UVs[index] )
					{ Color = new Color( color.x, color.y, color.z, color.w ) };
			}
			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices.AsSpan() );
			mesh.CreateIndexBuffer( vertices.Length, Enumerable.Range( 0, vertices.Length ).ToArray() );
			mesh.Bounds = BBox.FromPoints( vertices.Select( v => v.Position ) );
			builder.AddMesh( mesh );
		}
		return effectModels[key] = builder.Create();
	}
}
