using Sandbox;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace REEngine.DeadRising;

internal sealed class MapModelLoader( MapSource source, MapMaterialLoader materials, string prefix, TerrainOverlap overlap )
{
	int serial;
	readonly Dictionary<(string Mesh, string Material), Model> models = new();

	internal Model Get( string path, string material )
	{
		if ( models.TryGetValue( (path, material), out var existing ) ) return existing;
		var data = new AssetData( source.Read( path + ".240424828" ) );
		return Build( path, material, data, 0 );
	}

	Model Build( string path, string material, AssetData data, int level )
	{
		var name = $"{prefix}_model_{serial++}";
		var model = Model.Builder.WithName( name );
		Add( model, path, material, data, level );
		return models[(path, material)] = model.Create();
	}

	// The same clipped triangles feed the render and collision meshes.
	static void AddCorners( List<SimpleVertex> extra, ItemMesh sourceMesh, AssetData data, int first, int offset, Vector3[] corners )
	{
		SimpleVertex Read( int n ) => ModelLoader.ReadVertex( sourceMesh, data.Bytes, first + data.U16( offset + 2 * n ) );
		var a = Read( 0 );
		var b = Read( 1 );
		var c = Read( 2 );
		foreach ( var w in corners )
		{
			extra.Add( new SimpleVertex(
				a.position + (b.position - a.position) * w.y + (c.position - a.position) * w.z,
				a.normal * w.x + b.normal * w.y + c.normal * w.z,
				a.tangent * w.x + b.tangent * w.y + c.tangent * w.z,
				a.texcoord * w.x + b.texcoord * w.y + c.texcoord * w.z ) );
		}
	}

	void Add( ModelBuilder model, string path, string material, AssetData data, int level, int side = 0 )
	{
		var sourceMesh = new ItemMesh( data, true, level );
		overlap.TryGet( path, out var cuts );
		var surfaces = source.Surfaces( material );
		foreach ( var section in sourceMesh.Sections )
		{
			if ( !surfaces.TryGetValue( section.Material, out var surface ) )
				throw new InvalidDataException( $"Missing material {section.Material} for {path}" );

			var indices = new int[section.Count];
			List<SimpleVertex> extra = null;
			int maximum = -1, count = 0;
			for ( int i = 0; i < indices.Length; i += 3 )
			{
				int offset = section.Index + 2 * i;
				if ( cuts is not null && cuts.TryGetValue( offset, out var corners ) )
				{
					if ( corners.Length == 0 ) continue;
					extra ??= [];
					AddCorners( extra, sourceMesh, data, section.Vertex, offset, corners );
					continue;
				}
				for ( int j = 0; j < 3; j++ )
				{
					int index = data.U16( offset + 2 * j );
					indices[count++] = index;
					maximum = Math.Max( index, maximum );
				}
			}
			int added = extra?.Count ?? 0;
			if ( count + added == 0 ) continue;
			if ( count + added != indices.Length ) Array.Resize( ref indices, count + added );

			// Gather lowered shutters at their headers. The grille and
			// surrounding frame keep their matching collision surfaces.
			bool hardware = path.EndsWith( "/sm_400_400_northplaza_05_terrain.mesh" ) &&
				section.Material == "M_CI_MetalgrilleB_A_Default";
			bool plaza = path.Contains( "/sm_100_999_entranceplaza_" ) &&
				section.Material.StartsWith( "M_PP_Metalgrille", StringComparison.OrdinalIgnoreCase );
			var vertices = new SimpleVertex[maximum + 1 + added];
			var points = new Vector3[vertices.Length];
			for ( int i = 0; i <= maximum; ++i )
			{
				var vertex = ModelLoader.ReadVertex( sourceMesh, data.Bytes, section.Vertex + i );
				if ( hardware || plaza )
				{
					float z = vertex.position.z;
					float top = hardware ? 400 : z > 300 ? 477 : 161;
					vertex.position = vertex.position.WithZ( z + Math.Max( 0, top - z ) * 0.76f );
				}
				vertices[i] = vertex;
				points[i] = vertex.position;
			}

			for ( int i = 0; i < added; i++ )
			{
				int index = maximum + 1 + i;
				vertices[index] = extra[i];
				points[index] = extra[i].position;
				indices[count + i] = index;
			}

			if ( side != 0 )
			{
				// Frame, glass and lettering use a common pivot between the
				// two leaves. No triangles cross the center seam.
				var half = new List<SimpleVertex>();
				for ( int i = 0; i < indices.Length; i += 3 )
				{
					var a = vertices[indices[i]];
					var b = vertices[indices[i + 1]];
					var c = vertices[indices[i + 2]];
					if ( (a.position.y + b.position.y + c.position.y) * side <= 0 ) continue;
					half.Add( a );
					half.Add( b );
					half.Add( c );
				}
				if ( half.Count == 0 ) continue;
				vertices = half.ToArray();
				points = vertices.Select( v => v.position ).ToArray();
				indices = Enumerable.Range( 0, vertices.Length ).ToArray();
			}

			var mesh = new Mesh( materials.Get( surface ) );
			mesh.CreateVertexBuffer( vertices.Length, vertices );
			mesh.CreateIndexBuffer( indices.Length, indices );
			mesh.Bounds = BBox.FromPoints( points );
			model.AddMesh( mesh );
			if ( surface.Shader != "env_decal" ) model.AddCollisionMesh( points, indices );
		}
	}

	// A door may have its own glass, lettering and trim. Combine pieces
	// at the same transform so Use works on any part, including the pane.
	internal void PlaceDoors( GameObject root, Vector3 center, HashSet<SceneFile.Instance> instances )
	{
		static string Key( SceneFile.Instance item )
		{
			if ( !item.Path.StartsWith( "item/model/om/" ) || !item.Path.EndsWith( ".mesh" ) ) return null;
			var name = Path.GetFileNameWithoutExtension( item.Path ).Split( '_' )[0];
			// Leave the Alfresca restroom entrance (om0148) in the static
			// geometry. Neither layout has a floor behind it.
			return name is "om010e" or "om010f" or "om0114" or "om011c" or "om011d" or "om012a" or
				"om0138" or "om0143" or "om0144" or "om0145" or "om0148b" ? name : null;
		}

		var doors = instances.Where( x => Key( x ) is not null ).ToList();
		instances.ExceptWith( doors );
		var pairs = new List<MallDoor>();
		var leaves = new Dictionary<(string, int), Model>();
		foreach ( var parts in doors.GroupBy( x => (Name: Key( x ), x.Placement) ) )
		{
			var (name, placement) = parts.Key;
			MallDoor BuildLeaf( int side )
			{
				if ( !leaves.TryGetValue( (name, side), out var model ) )
				{
					var builder = Model.Builder.WithName( $"{prefix}_door_{name}_{side}" );
					foreach ( var part in parts )
					{
						var file = new AssetData( source.Read( part.Path + ".240424828" ) );
						Add( builder, part.Path, part.Material, file, 0, side );
					}
					leaves.Add( (name, side), model = builder.Create() );
				}

				var go = new GameObject( root, true, name );
				go.LocalTransform = placement.Local( center );

				// The cinema and Wonderland Plaza keep these doors open
				// against the wall. Start them across the frame so Use
				// clears the opening.
				if ( name is "om0138" or "om0144" ) go.LocalRotation *= Rotation.FromYaw( 90 );

				go.AddComponent<ModelRenderer>().Model = model;
				go.AddComponent<ModelCollider>().Model = model;
				return go.AddComponent<MallDoor>();
			}

			if ( name == "om012a" )
			{
				// Alfresca Plaza has two sliding leaves in a single frame.
				var a = BuildLeaf( -1 );
				var b = BuildLeaf( 1 );
				a.Partner = b;
				b.Partner = a;
				a.Slide = Vector3.Right * MapPlacement.Inches;
				b.Slide = -a.Slide;
				continue;
			}

			var door = BuildLeaf( 0 );
			if ( name != "om011d" ) continue;
			var go = door.GameObject;
			var model = leaves[(name, 0)];
			var edge = go.LocalTransform.PointToWorld( Vector3.Forward * model.Bounds.Maxs.x );
			foreach ( var other in pairs )
			{
				if ( other.Partner.IsValid() ) continue;
				var tip = other.LocalTransform.PointToWorld( Vector3.Forward * model.Bounds.Maxs.x );
				if ( tip.Distance( edge ) > 4 ) continue;
				door.Partner = other;
				other.Partner = door;
				break;
			}
			pairs.Add( door );
		}
	}

	internal void Place( GameObject root, Vector3 center,
		IGrouping<(string Path, string Material), SceneFile.Instance> group, MapDetail detail )
	{
		var (path, material) = group.Key;
		var data = new AssetData( source.Read( path + ".240424828" ) );
		int main = data.Address( 32, 64 );
		int levels = data.Byte( main );

		// Copies share one model. Measure from the nearest transformed
		// bounds so a large building stays detailed when standing inside it.
		var bounds = MapPlacement.MeshBounds( data );
		var boxes = group.Select( item => item.Placement.Bounds( bounds, center ) ).ToList();
		if ( boxes.Any( b => b.Mins.Length > 24000 || b.Maxs.Length > 24000 ) ) detail.StreamNavigation();
		float distance = boxes.Min( b => b.ClosestPoint( Vector3.Zero ).Length );
		int wanted = distance > 45 * MapPlacement.Inches ? 2 : distance > 16 * MapPlacement.Inches ? 1 : 0;
		int selected = Math.Clamp( wanted, 0, Math.Max( 0, levels - 1 ) );
		// Face offsets refer to the first detail level.
		if ( overlap.TryGet( path, out _ ) ) selected = 0;
		var model = Build( path, material, data, selected );
		var renderers = new List<ModelRenderer>();
		foreach ( var instance in group )
		{
			var go = new GameObject( root, true, Path.GetFileNameWithoutExtension( instance.Path ) );
			go.LocalTransform = instance.Placement.Local( center );
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = model;
			renderers.Add( renderer );
			if ( model.PhysicsBounds.Size.Length > 0 )
			{
				go.AddComponent<ModelCollider>().Model = model;
				DisplayStock.Attach( go, GameMount.Current );
			}
		}

		if ( selected > 0 ) detail.Groups.Add( new MapDetail.Group( path, material, boxes, renderers ) );
	}
}

// Distant objects start with a smaller authored LOD. Upgrade the model
// for all copies on approach, spreading expensive builds across frames.
[Hide]
public sealed class MapDetail : Component, Component.ExecuteInEditor
{
	// SceneLoader builds a template. Only serialized properties reach the
	// playable copy, so keep file references here and reopen on demand.
	public sealed record Group( string Mesh, string Material, List<BBox> Boxes, List<ModelRenderer> Targets );
	[Property] public List<Group> Groups { get; set; } = [];
	[Property] public bool LocalNavigation { get; set; }

	readonly Queue<Group> pending = new();
	readonly HashSet<(int, int)> navigation = new();
	MapModelLoader models;
	Vector3 last;

	// A few maps include kilometres of distant terrain. Keep the full
	// collision, but build navigation incrementally near the player.
	internal void StreamNavigation()
	{
		var nav = Scene.NavMesh;
		if ( !nav.IsEnabled || nav.CustomBounds || nav.DeferGeneration ) return;
		nav.DeferGeneration = true;
		LocalNavigation = true;
	}

	void UpdateNavigation( Vector3 position )
	{
		if ( !LocalNavigation || !Scene.NavMesh.IsEnabled ) return;
		const float step = 1536;
		int x = (int)MathF.Round( position.x / step );
		int y = (int)MathF.Round( position.y / step );
		if ( !navigation.Add( (x, y) ) ) return;
		var center = new Vector3( x * step, y * step, position.z );
		var radius = new Vector3( step, step, 4096 );
		Scene.NavMesh.RequestTilesGeneration( new BBox( center - radius, center + radius ) );
	}

	protected override void OnUpdate()
	{
		var camera = MapLoader.View( Scene );
		if ( !camera.IsValid() ) return;
		UpdateNavigation( camera.WorldPosition );
		var point = WorldTransform.PointToLocal( camera.WorldPosition );
		if ( last.Distance( point ) > 100 )
		{
			last = point;
			pending.Clear();
			foreach ( var group in Groups )
				if ( group.Boxes.Any( box => box.ClosestPoint( point ).Distance( point ) < 15 * MapPlacement.Inches ) )
					pending.Enqueue( group );
		}

		if ( !pending.TryDequeue( out var entry ) ) return;
		Groups.Remove( entry );
		if ( GameMount.Current is null ) return;
		models ??= GameMount.Current.Details( GameObject.Id.ToString( "N" ) );
		var model = models.Get( entry.Mesh, entry.Material );
		foreach ( var target in entry.Targets )
		{
			if ( !target.IsValid() ) continue;
			target.Model = model;
			var collider = target.GameObject.GetComponent<ModelCollider>();
			if ( collider.IsValid() && model.PhysicsBounds.Size.Length > 0 ) collider.Model = model;
		}
	}
}
