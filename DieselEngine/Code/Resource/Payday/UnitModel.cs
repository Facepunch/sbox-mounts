namespace Diesel;

static partial class UnitModel
{
	public sealed record Result( Model Model, bool HasGraphics, bool HasCollision )
	{
		public static Result Empty { get; } = new( null, false, false );
		public Transform? CameraLens { get; init; }
		public Dictionary<string, BBox> DamageBodies { get; init; } = [];
		public List<DoorPart> DoorParts { get; init; }
	}
	/// <summary>Compatibility-repaired Diesel XML. Prefer <see cref="BundleDatabase.Units"/> for unit/object files.</summary>
	public static XmlNode Xml( byte[] bytes ) => UnitResources.ParseXml( bytes );

	public sealed record BrowseInfo( UnitKind Kind, bool HasCollision );

	internal static BrowseInfo DescribeForBrowser( BundleDatabase database, string unit, XmlNode definition, string objectPath, XmlNode obj )
	{
		if ( !database.Entries.ContainsKey( (IdString.Hash( "model" ), IdString.Hash( objectPath )) ) ) return null;
		var geometry = UnitGeometry.Read( definition, obj );
		return geometry.Graphics.Count > 0 ? new( UnitClassification.Classify( unit, definition ), geometry.Collision.Count > 0 ) : null;
	}

	public static Result BuildPlaced( BundleDatabase database, MapMaterials materials, string unit, string resourceName, string materialVariation, string meshVariation )
	{
		if ( ArticulatedDoorDefinition.Find( database, unit, meshVariation ) is { } articulated )
			return BuildArticulatedDoor( database, materials, unit, resourceName, materialVariation, meshVariation, articulated );
		return BuildCore( database, materials, unit, resourceName, materialVariation, meshVariation, false );
	}

	public static Result BuildBrowser( BundleDatabase database, MapMaterials materials, string unit, string resourceName )
		=> BuildCore( database, materials, unit, resourceName, null, null, true );

	internal static Result BuildDebris( BundleDatabase database, MapMaterials materials, string unit, string resourceName, HashSet<ulong> objects )
		=> BuildCore( database, materials, unit, resourceName, null, null, false, objects, includeChildGraphics: true );

	/// <summary>
	/// Apply sequences in order using lenient visibility evaluation; later toggles win.
	/// Returns null when visibility is unchanged.
	/// </summary>
	public static Result BuildSequenceState( BundleDatabase database, MapMaterials materials, string unit, string resourceName, string materialVariation, IReadOnlyList<string> sequences )
	{
		var units = database.Units;
		if ( units.Object( units.ObjectPath( unit ) ) is not { } obj || units.SequenceManager( obj ) is not { } root ) return null;
		// Filter unknown names before UnitGeometry validates the entire override set.
		var graphics = UnitGeometry.GraphicsObjects( obj ).Select( e => e.Attribute( "name" ) ).ToHashSet();
		var bodies = (obj.Element( "bodies" )?.Elements( "body" ) ?? []).Select( e => e.Attribute( "name" ) ).ToHashSet();
		var merged = new SequenceVisibility();
		foreach ( var sequence in sequences )
			if ( SequenceVisibility.Read( root, sequence, lenient: true ) is { } state && Consistent( state, graphics, bodies ) )
			{
				foreach ( var (name, enabled) in state.Objects ) if ( graphics.Contains( name ) ) merged.Objects[name] = enabled;
				foreach ( var (name, enabled) in state.Bodies ) if ( bodies.Contains( name ) ) merged.Bodies[name] = enabled;
			}
		if ( merged.Objects.Count + merged.Bodies.Count == 0 ) return null;
		return BuildCore( database, materials, unit, resourceName, materialVariation, null, false, runtimeVisibility: merged );
	}

	/// <summary>
	/// Reject partial states that hide meshes without replacement geometry or collision removal.
	/// Their missing replacement may depend on unsupported actions.
	/// </summary>
	static bool Consistent( SequenceVisibility state, HashSet<string> graphics, HashSet<string> bodies )
	{
		bool shows = state.Objects.Any( o => o.Value && graphics.Contains( o.Key ) );
		bool hides = state.Objects.Any( o => !o.Value && graphics.Contains( o.Key ) );
		bool removesBody = state.Bodies.Any( b => !b.Value && bodies.Contains( b.Key ) );
		return shows || removesBody || !hides;
	}

	static Result BuildCore( BundleDatabase database, MapMaterials materials, string unit, string resourceName, string materialVariation, string meshVariation, bool browser, HashSet<ulong> parts = null, bool excludeParts = false, SequenceVisibility runtimeVisibility = null, bool includeChildGraphics = false )
	{
		var units = database.Units;
		if ( units.Unit( unit ) is not { } definition || units.ObjectPath( unit ) is not { } objectPath
			|| units.Object( objectPath ) is not { } obj ) return null;
		SequenceVisibility visibility = runtimeVisibility;
		if ( runtimeVisibility is null && obj.Element( "sequence_manager" ) is not null )
		{
			try
			{
				if ( units.SequenceManager( obj ) is { } root )
					visibility = SequenceVisibility.Read( root, string.IsNullOrEmpty( meshVariation ) ? "default" : meshVariation );
			}
			catch ( Exception e ) { Log.Warning( $"PAYDAY mesh variation {unit}/{meshVariation}: {e.Message}" ); }
		}
		var geometry = UnitGeometry.Read( definition, obj, visibility );
		bool movablePreview = browser && UnitClassification.Classify( unit, definition ) == UnitKind.Prop;
		var graphics = geometry.Graphics;
		var collision = geometry.Collision;
		if ( units.Model( objectPath ) is not { } file ) return null;
		if ( parts is not null )
		{
			var graphicParts = parts;
			if ( includeChildGraphics )
			{
				// Visible meshes descend from each body's named collision object.
				graphicParts = new HashSet<ulong>( parts );
				var nodes = file.RigNodes.ToDictionary( n => n.Id );
				foreach ( var node in nodes.Values )
				{
					var current = node;
					var visited = new HashSet<uint>();
					while ( visited.Add( current.Id ) )
					{
						if ( parts.Contains( current.Name ) ) { graphicParts.Add( node.Name ); break; }
						if ( !nodes.TryGetValue( current.Parent, out current ) ) break;
					}
				}
			}
			graphics.RemoveWhere( id => graphicParts.Contains( id ) == excludeParts );
			collision.RemoveWhere( id => parts.Contains( id ) == excludeParts );
		}
		var selected = new HashSet<ulong>( graphics );
		selected.UnionWith( collision );
		if ( selected.Count == 0 ) return Result.Empty;
		string orientation = (string)obj.Element( "diesel" )?.Attribute( "orientation_object" );
		string materialConfig = obj.Element( "diesel" )?.Attribute( "materials" );
		string defaultConfig = materialConfig;
		materialConfig = materials.SelectConfig( materialConfig, materialVariation );
		var batches = new Dictionary<Material, List<Vertex>>();
		var collisionVertices = new List<Vector3>();
		var collisionIndices = new List<int>();
		var collisionSurfaces = new List<string>();
		var surfaceWeights = new Dictionary<string, int>();
		var graphicSurfaceWeights = new Dictionary<string, int>();
		void Weight( string surface, int weight )
		{
			if ( surface is not null && surface != "default" ) surfaceWeights[surface] = surfaceWeights.GetValueOrDefault( surface ) + weight;
		}
		var collisionHulls = new List<Vector3[]>();
		var massShapes = new Dictionary<ulong, Vector3[]>();
		var damageBodies = new Dictionary<string, BBox>( StringComparer.Ordinal );
		void AddDamageBounds( ulong name, Vector3[] points )
		{
			if ( points.Length == 0 || !geometry.CollisionBodies.TryGetValue( name, out var body ) || string.IsNullOrEmpty( body ) ) return;
			var bounds = BBox.FromPoints( points );
			damageBodies[body] = damageBodies.TryGetValue( body, out var previous )
				? BBox.FromPoints( new[] { previous.Mins, previous.Maxs, bounds.Mins, bounds.Maxs } ) : bounds;
		}
		Vector3? cameraLamp = null;
		foreach ( var part in file.ReadGeometry( selected, orientation is null ? 0 : IdString.Hash( orientation ) ) )
		{
			if ( MapInteractionDefinition.IsCamera( definition ) && part.Name == IdString.Hash( "g_lamp" ) && part.Positions.Length > 0 )
				cameraLamp = BBox.FromPoints( part.Positions ).Center;
			if ( collision.Contains( part.Name ) )
			{
				string authored = geometry.CollisionMaterials.GetValueOrDefault( part.Name );
				var triangleSurfaces = Enumerable.Repeat( authored is null ? null : SurfaceMapping.Resolve( authored ), part.Indices.Length / 3 ).ToArray();
				if ( authored is null )
					foreach ( var draw in part.Draws )
						for ( int t = draw.Start / 3; t < (draw.Start + draw.Count) / 3 && t < triangleSurfaces.Length; t++ )
							triangleSurfaces[t] = materials.AuthoredSurface( materialConfig, draw.Material, defaultConfig ) is { Length: > 0 } hitMaterial
								? SurfaceMapping.Resolve( hitMaterial ) : null;
				foreach ( var surface in triangleSurfaces ) Weight( surface, 1 );
				AddDamageBounds( part.Name, part.Positions );
				if ( movablePreview ) massShapes[part.Name] = part.Positions;
				// Moving props/doors need convex hulls; static geometry retains exact triangles.
				if ( geometry.CollisionTypes.GetValueOrDefault( part.Name ) == "convex" || movablePreview || (parts is not null && !excludeParts) )
					collisionHulls.Add( part.Positions );
				else
				{
					int start = collisionVertices.Count;
					collisionVertices.AddRange( part.Positions );
					collisionIndices.AddRange( part.Indices.Select( i => i + start ) );
					collisionSurfaces.AddRange( triangleSurfaces );
				}
			}
			if ( !graphics.Contains( part.Name ) ) continue;
			foreach ( var draw in part.Draws )
			{
				if ( draw.Count == 0 ) continue;
				string graphicSurface = materials.SurfaceName( materialConfig, draw.Material, defaultConfig );
				if ( graphicSurface != "default" ) graphicSurfaceWeights[graphicSurface] = graphicSurfaceWeights.GetValueOrDefault( graphicSurface ) + draw.Count;
				var material = materials.ResolveVariant( materialConfig, draw.Material, defaultConfig );
				if ( material is null ) continue;
				if ( !batches.TryGetValue( material, out var vertices ) ) batches[material] = vertices = [];
				for ( int i = draw.Start; i < draw.Start + draw.Count; i += 3 )
				{
					int ia = part.Indices[i], ib = part.Indices[i + 1], ic = part.Indices[i + 2];
					var a = part.Positions[ia];
					var b = part.Positions[ib];
					var c = part.Positions[ic];
					var faceNormal = Vector3.Cross( b - a, c - a ).Normal;
					var uv1 = part.UVs[ib] - part.UVs[ia];
					var uv2 = part.UVs[ic] - part.UVs[ia];
					float determinant = uv1.x * uv2.y - uv1.y * uv2.x;
					var tangent = MathF.Abs( determinant ) > 0.000001f ? ((b - a) * uv2.y - (c - a) * uv1.y) / determinant : b - a;
					var bitangent = MathF.Abs( determinant ) > 0.000001f ? ((c - a) * uv1.x - (b - a) * uv2.x) / determinant : Vector3.Cross( faceNormal, tangent );
					for ( int j = 0; j < 3; j++ )
					{
						int index = part.Indices[i + j];
						var normal = part.Normals[index].LengthSquared > 0.01f ? part.Normals[index] : faceNormal;
						var vertexTangent = (tangent - normal * Vector3.Dot( normal, tangent )).Normal;
						if ( vertexTangent.LengthSquared < 0.01f )
							vertexTangent = Vector3.Cross( MathF.Abs( normal.z ) < 0.9f ? Vector3.Up : Vector3.Forward, normal ).Normal;
						var vertex = new Vertex( part.Positions[index], normal, vertexTangent, part.UVs[index] );
						float sign = Vector3.Dot( Vector3.Cross( normal, vertexTangent ), bitangent ) < 0 ? -1f : 1f;
						vertex.Tangent = new Vector4( vertexTangent.x, vertexTangent.y, vertexTangent.z, sign );
						var color = part.Colors[index];
						vertex.Color = new Color( color.x, color.y, color.z, color.w );
						vertices.Add( vertex );
					}
				}
			}
		}
		var primitives = file.ReadCollisionPrimitives( geometry.CollisionTypes
			.Where( p => collision.Contains( p.Key ) ).ToDictionary( p => p.Key, p => p.Value ),
			orientation is null ? 0 : IdString.Hash( orientation ) ).ToArray();
		foreach ( var primitive in primitives ) AddDamageBounds( primitive.Name, primitive.Points );
		foreach ( var primitive in primitives ) Weight( SurfaceMapping.Resolve( geometry.CollisionMaterials.GetValueOrDefault( primitive.Name ) ), 1 );
		if ( batches.Count == 0 && collisionIndices.Count == 0 && primitives.Length == 0 && collisionHulls.Count == 0 ) return Result.Empty;
		var builder = Model.Builder.WithName( resourceName );
		// One hull surface per rigid body; keep mixed-material props in a single body.
		string bodySurface = surfaceWeights.OrderByDescending( p => p.Value ).Select( p => p.Key ).FirstOrDefault();
		bodySurface ??= graphicSurfaceWeights.OrderByDescending( p => p.Value ).Select( p => p.Key ).FirstOrDefault() ?? "default";
		builder.WithSurface( DieselSurfaces.Get( bodySurface ).ResourceName );
		if ( movablePreview )
		{
			foreach ( var primitive in primitives ) massShapes[primitive.Name] = primitive.Points;
			var boxes = primitives.Where( p => p.BoxVolume.HasValue ).ToDictionary( p => p.Name, p => p.BoxVolume.Value );
			if ( massShapes.Count > 0 ) builder.WithMass( PropMass.Calculate( massShapes, geometry, materials.PhysicsDensities, boxes ) );
		}
		foreach ( var (material, vertices) in batches )
		{
			if ( vertices.Count == 0 ) continue;
			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer( vertices.Count, vertices );
			mesh.CreateIndexBuffer( vertices.Count, Enumerable.Range( 0, vertices.Count ).ToArray() );
			mesh.Bounds = BBox.FromPoints( vertices.Select( v => v.Position ) );
			builder.AddMesh( mesh );
		}
		if ( collisionIndices.Count > 0 )
		{
			for ( int i = 0; i < collisionSurfaces.Count; i++ ) collisionSurfaces[i] ??= bodySurface;
			var surfaces = collisionSurfaces.Distinct().ToList();
			foreach ( var surface in surfaces ) builder.AddSurface( DieselSurfaces.Get( surface ) );
			builder.AddCollisionMesh( collisionVertices.ToArray(), collisionIndices.ToArray(),
				collisionSurfaces.Select( s => (byte)surfaces.IndexOf( s ) ).ToArray() );
		}
		foreach ( var hull in collisionHulls ) builder.AddCollisionHull( hull.AsSpan() );
		foreach ( var primitive in primitives ) builder.AddCollisionHull( primitive.Points.AsSpan() );
		Transform? lens = null;
		if ( MapInteractionDefinition.IsCamera( definition ) )
		{
			var pose = file.Pose( null, 0 );
			System.Numerics.Matrix4x4.Invert( file.NodePose( pose, orientation ), out var root );
			var head = ModelFile.Convert( file.NodePose( pose, "g_security_camera" ) * root );
			var lamp = ModelFile.Convert( file.NodePose( pose, "g_lamp" ) * root );
			// Lens/indicator face the head's Diesel -Y; account for head and root offsets.
			lens = new Transform( (cameraLamp ?? lamp.Position) - head.Rotation.Forward, Rotation.LookAt( -head.Rotation.Forward, head.Rotation.Up ) );
		}
		return new( builder.Create(), batches.Count > 0, collisionIndices.Count > 0 || primitives.Length > 0 || collisionHulls.Count > 0 )
			{ CameraLens = lens, DamageBodies = damageBodies };
	}

}
