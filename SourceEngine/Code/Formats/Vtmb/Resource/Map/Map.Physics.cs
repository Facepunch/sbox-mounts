using System;

namespace Source1.Vtmb;

partial class MapLoader
{
	private const int MaxUnsimplifiedHullVertices = 44;

	/// <summary>
	/// Collision for brush model <paramref name="modelIndex"/> from its PHYSCOLLIDE solids. Solid, window and grate
	/// contents block movement, and grate-only brushes are tagged <c>grate</c> because bullets and sight pass them; player
	/// clip blocks only what collides with the <c>playerclip</c> tag. NPC clip
	/// is omitted. Displacements arrive as MOPP triangle meshes with per-triangle surfaces.
	/// </summary>
	private void BuildWorldPhysics( BspFile bsp, GameObject target, int modelIndex )
	{
		var groups = new Dictionary<string, PhysicsGroup>();
		var brushContents = modelIndex > 0 ? bsp.ModelBrushContents( modelIndex ) : 0;
		var gratesOnly = (brushContents & BspContents.Grate) != 0 && (brushContents & (BspContents.Solid | BspContents.Window)) == 0;
		var waterIndex = 0;
		foreach ( var solid in bsp.ReadCollision( modelIndex, FullPath ) )
		{
			if ( solid.Fluid is { } fluid )
			{
				BuildWaterPhysics( target, modelIndex, waterIndex++, solid, fluid );
				continue;
			}
			var blocks = (solid.Contents & (BspContents.Solid | BspContents.Window | BspContents.Grate)) != 0;
			var playerClip = !blocks && (solid.Contents & BspContents.PlayerClip) != 0;
			if ( !blocks && !playerClip )
				continue;
			var grate = blocks && (gratesOnly || (solid.Contents & (BspContents.Solid | BspContents.Window)) == 0);
			var tag = playerClip ? "playerclip" : grate ? "grate" : "";
			if ( !groups.TryGetValue( tag, out var group ) )
				groups.Add( tag, group = new PhysicsGroup() );
			var body = group.GetBody( this, solid.SurfaceProperty );
			foreach ( var convex in solid.Convexes )
			{
				PhysicsBodyBuilder.HullSimplify? simplify = convex.Length > MaxUnsimplifiedHullVertices
					? new PhysicsBodyBuilder.HullSimplify { Method = PhysicsBodyBuilder.SimplifyMethod.IVR }
					: null;
				body.AddHull( convex, simplify: simplify );
			}

			if ( solid.Triangles.Count == 0 )
				continue;
			var vertices = solid.Triangles.ToArray();
			var indices = new uint[vertices.Length];
			for ( uint i = 0; i < indices.Length; i++ )
				indices[i] = i;
			var materials = new byte[vertices.Length / 3];
			for ( var i = 0; i < materials.Length; i++ )
				materials[i] = group.GetMaterial( this, solid.TriangleSurfaces[i] );
			body.AddMesh( vertices, indices, materials );
		}

		foreach ( var (tag, group) in groups )
		{
			var owner = target;
			if ( tag.Length > 0 )
			{
				owner = new GameObject( true, tag )
				{
					Parent = target,
					IsStatic = target.IsStatic
				};
				owner.Tags.Add( tag );
			}

			var physics = PhysicsGroupDescription.Create( $"{ResourcePrefix}/model_{modelIndex}{(tag.Length > 0 ? "_" + tag : "")}.vphys",
				group.Bodies.Values.ToList(), group.Surfaces );
			_physics.Add( physics );
			var collider = owner.AddComponent<PhysicsCollider>( false );
			// Movers' collision is keyframed: it follows the object as it moves.
			collider.Static = target.IsStatic;
			collider.Physics = physics;
			collider.Enabled = true;
		}
	}

	private sealed class PhysicsGroup
	{
		public readonly Dictionary<string, PhysicsBodyBuilder> Bodies = [];
		public readonly List<Surface> Surfaces = [];
		private readonly Dictionary<string, byte> materials = [];

		public PhysicsBodyBuilder GetBody( MapLoader loader, string surface )
		{
			if ( !Bodies.TryGetValue( surface, out var body ) )
				Bodies.Add( surface, body = new PhysicsBodyBuilder { Mass = 1000, Surface = loader.Host.GetSurface( surface, loader.FullPath ) } );
			return body;
		}

		/// <summary>A mesh triangle's index into <see cref="Surfaces"/>, the native 256-entry material table.</summary>
		public byte GetMaterial( MapLoader loader, string surface )
		{
			if ( materials.TryGetValue( surface, out var index ) )
				return index;
			if ( Surfaces.Count >= 256 )
				return 0;
			index = (byte)Surfaces.Count;
			Surfaces.Add( loader.Host.GetSurface( surface, loader.FullPath ) );
			materials.Add( surface, index );
			return index;
		}
	}
}
