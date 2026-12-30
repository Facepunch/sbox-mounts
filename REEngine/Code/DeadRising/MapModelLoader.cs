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
		var sourceMesh = new ItemMesh( data, true, level );
		overlap.TryGet( path, out var removed );
		var surfaces = source.Surfaces( material );
		var name = $"{prefix}_model_{serial++}";
		var model = Model.Builder.WithName( name );
		foreach ( var section in sourceMesh.Sections )
		{
			if ( !surfaces.TryGetValue( section.Material, out var surface ) )
				throw new InvalidDataException( $"Missing material {section.Material} for {path}" );

			var indices = new int[section.Count];
			int maximum = 0, count = 0;
			for ( int i = 0; i < indices.Length; i += 3 )
			{
				int offset = section.Index + 2 * i;
				if ( removed?.Contains( offset ) == true ) continue;
				for ( int j = 0; j < 3; j++ )
				{
					int index = data.U16( offset + 2 * j );
					indices[count++] = index;
					maximum = Math.Max( index, maximum );
				}
			}
			if ( count == 0 ) continue;
			if ( count < indices.Length ) Array.Resize( ref indices, count );

			// The entrance shutters are authored fully lowered on two
			// floors. Gather only the grille at its header so the opening
			// and the fixed frame retain their original collision.
			bool grille = path.Contains( "/sm_100_999_entranceplaza_" ) &&
				section.Material.StartsWith( "M_PP_Metalgrille", StringComparison.OrdinalIgnoreCase );
			var vertices = new SimpleVertex[maximum + 1];
			var points = new Vector3[vertices.Length];
			for ( int i = 0; i < vertices.Length; ++i )
			{
				var vertex = ModelLoader.ReadVertex( sourceMesh, data.Bytes, section.Vertex + i );
				if ( grille )
				{
					float z = vertex.position.z;
					float top = z > 300 ? 477 : 161;
					vertex.position = vertex.position.WithZ( z + Math.Max( 0, top - z ) * 0.76f );
				}
				vertices[i] = vertex;
				points[i] = vertex.position;
			}

			var mesh = new Mesh( materials.Get( surface ) );
			mesh.CreateVertexBuffer( vertices.Length, vertices );
			mesh.CreateIndexBuffer( indices.Length, indices );
			mesh.Bounds = BBox.FromPoints( points );
			model.AddMesh( mesh );
			if ( surface.Shader != "env_decal" ) model.AddCollisionMesh( points, indices );
		}

		return models[(path, material)] = model.Create();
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
			if ( model.PhysicsBounds.Size.Length > 0 ) go.AddComponent<ModelCollider>().Model = model;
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
		if ( !Scene.Camera.IsValid() ) return;
		UpdateNavigation( Scene.Camera.WorldPosition );
		var point = WorldTransform.PointToLocal( Scene.Camera.WorldPosition );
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
