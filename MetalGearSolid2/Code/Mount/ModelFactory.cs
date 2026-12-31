using System.Linq;
using Mgs2Tanker.Formats;
using Sandbox;

namespace Mgs2Tanker;

/// <summary>Turns a reader mesh (MGS2 space) into an s&amp;box Model. Shared by prop and level loaders.</summary>
internal static class ModelFactory
{
	const string FallbackMaterial = "materials/default.vmat";
	const string Shader = "complex"; // engine stock lit shader; texture input "Color"
	const string OverlayShader = "static_overlay"; // engine stock overlay shader: F_BLEND_MODE 4 additive, 5 multiply

	internal static Model Build( Mgs2TankerMount mount, CmdlMesh src, string name, bool meshCollision )
	{
		int n = src.Positions.Length;
		var pos = new Vector3[n];
		var verts = new System.Collections.Generic.List<SimpleVertex>( n );
		var normals = MeshFixups.RecomputeMissingNormals( src );
		for ( int i = 0; i < n; i++ )
		{
			pos[i] = ToVec( Units.ToSbox( src.Positions[i] ) );
			var nrm = ToVec( Units.NormalToSbox( normals[i] ) );
			verts.Add( new SimpleVertex( pos[i], nrm, TangentFor( nrm ), new Vector2( src.Uvs[i].X, src.Uvs[i].Y ) ) );
		}
		// Glow and shadow cards (MGS2's additive and subtractive textures) are drawn from both sides, as in the game;
		// glow domes around lamps are not, or their two layers add up.
		var (idx, allSubs) = MeshFixups.DoubleSided( MeshFixups.RenderIndices( src.Indices ), src.Submeshes,
			s => MeshFixups.BlendFor( s.TextureName ) != BlendKind.Normal && MeshFixups.IsCard( src.Positions, src.Indices, s ) );

		var subs = allSubs.Where( s => s.IndexCount > 0 && !s.Hidden ).ToArray();
		var builder = Model.Builder.WithName( $"mgs2tanker/{name}" );
		// Keep each material on its own compact mesh. Large combined stages have thousands of
		// groups and can exceed the renderer's per-mesh material slots.
		foreach ( var batch in subs.GroupBy( s => s.TextureName ) )
		{
			var mesh = new Mesh( MaterialFor( mount, batch.Key ), MeshPrimitiveType.Triangles );
			var remap = new System.Collections.Generic.Dictionary<int, int>();
			var local = new System.Collections.Generic.List<SimpleVertex>();
			var triangles = new System.Collections.Generic.List<int>();
			foreach ( var part in batch )
				for ( int i = part.IndexStart; i < part.IndexStart + part.IndexCount; i++ )
				{
					int source = idx[i];
					if ( !remap.TryGetValue( source, out int dest ) )
					{
						remap[source] = dest = local.Count;
						local.Add( verts[source] );
					}
					triangles.Add( dest );
				}
			mesh.CreateVertexBuffer( local.Count, local );
			mesh.CreateIndexBuffer( triangles.Count, triangles );
			mesh.Bounds = BBox.FromPoints( remap.Keys.Select( i => pos[i] ).ToArray() );
			builder.AddMesh( mesh );
		}

		// Materials are made above, so every texture's alpha is known: see-through overlays (fog, shadows) don't collide.
		var collide = MeshFixups.CollisionIndices( idx, allSubs, t => MeshFixups.BlendFor( t ) != BlendKind.Normal
			|| mount.TextureAlpha.TryGetValue( t, out var a ) && a == AlphaMode.Translucent );
		if ( meshCollision ) { if ( collide.Length >= 3 ) builder.AddCollisionMesh( pos, collide ); }
		else
		{
			var hull = collide.Distinct().Select( i => pos[i] ).ToArray();
			if ( hull.Length >= 4 ) builder.AddCollisionHull( hull );
		}
		return builder.Create();
	}

	internal static Material MaterialFor( Mgs2TankerMount mount, string? textureName )
	{
		if ( textureName is null ) return Material.Load( FallbackMaterial );
		return mount.Materials.GetOrAdd( textureName, name =>
		{
			var rel = FileIndex.ResolveTexture( mount.Files!, name );
			var alpha = AlphaMode.Opaque;
			var blend = MeshFixups.BlendFor( name );
			var tex = rel is null ? null : CtxrTextureLoader.LoadFile( mount.Files!, rel, out alpha,
				blend == BlendKind.Subtract ? MeshFixups.SubtractToMultiply : MeshFixups.BridgePane( name ) ? MeshFixups.TintPane : null );
			mount.TextureAlpha[name] = alpha;
			if ( tex is null )
			{
				Log.Warning( $"Tanker: missing texture {name}" );
				return Material.Load( FallbackMaterial );
			}
			if ( blend != BlendKind.Normal )
			{
				// Glows add their colour (scaled by alpha); shadows multiply by their converted colour. Unlit, as in MGS2.
				var overlay = Material.Create( $"mgs2tanker/{name}.vmat", OverlayShader, true );
				overlay.Set( "Color", tex );
				overlay.Set( "Normal", FlatNormal.Value );
				overlay.Set( "AmbientOcclusion", Texture.White );
				overlay.SetFeature( "F_BLEND_MODE", blend == BlendKind.Additive ? 4 : 5 );
				return overlay;
			}
			var mat = Material.Create( $"mgs2tanker/{name}.vmat", Shader, true );
			mat.Set( "Color", tex );
			// Every texture the shader samples gets a value; left unset they can render as a dark checker.
			mat.Set( "Normal", FlatNormal.Value );
			mat.Set( "AmbientOcclusion", Texture.White );
			// Every surface from both sides: MGS2 builds many walls with only the face its camera sees, and from the
			// other side (a neighbouring room, a gap between rooms) they were missing.
			mat.SetFeature( "F_RENDER_BACKFACES", 1 );
			switch ( alpha )
			{
				case AlphaMode.Cutout:
					// Grates, railings and fences: cut out.
					mat.SetFeature( "F_ALPHA_TEST", 1 );
					break;
				case AlphaMode.Translucent:
					// Soft shadows, fog and glows: blended by their alpha.
					mat.SetFeature( "F_TRANSLUCENT", 1 );
					break;
				case AlphaMode.Glazed:
					// Wet decks and polished floors: blended, so the mirrored copy under them shows through, but still
					// solid underfoot (only Translucent surfaces lose their collision).
					mat.SetFeature( "F_TRANSLUCENT", 1 );
					mat.Set( "RoughnessScaleFactor", MeshFixups.BridgePane( name ) ? 1.95f : 1.55f );
					break;
			}
			return mat;
		} );
	}

	/// <summary>A 1×1 flat normal in the shader's packing (0.5 in red and green, roughness in blue), fairly rough.</summary>
	internal static readonly System.Lazy<Texture> FlatNormal = new( () =>
		Texture.Create( 1, 1, ImageFormat.RGBA8888 ).WithName( "mgs2tanker/flat_normal" ).WithData( new byte[] { 128, 128, 200, 128 } ).Finish() );

	// MGS2 meshes carry no tangents; give the shader any unit vector perpendicular to the normal
	// rather than a zero one.
	internal static Vector3 TangentFor( Vector3 n )
	{
		var axis = System.MathF.Abs( n.z ) < 0.9f ? new Vector3( 0, 0, 1 ) : new Vector3( 1, 0, 0 );
		var t = Vector3.Cross( axis, n );
		float len = t.Length;
		return len > 1e-6f ? t / len : new Vector3( 1, 0, 0 );
	}

	static Vector3 ToVec( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );
}
