using System;
using System.Runtime.InteropServices;
using SithEngine.Sith;

namespace SithEngine;

public sealed class JklMapLoader( GobEntry entry ) : SceneLoader<SithMount>
{
	private enum SurfaceVisualKind
	{
		Standard,
		Translucent,
		HorizonSky,
		CeilingSky
	}

	private readonly record struct SurfaceMaterialKey( int MaterialIndex, int ColormapIndex, SurfaceVisualKind Kind, int AnimFpsTenths );

	private sealed class MeshBatch
	{
		public readonly List<Vertex> Vertices = [];
		public readonly List<int> Indices = [];
		public BBox Bounds = new() { Mins = float.MaxValue, Maxs = float.MinValue };
	}

	private readonly List<Texture> _ownedTextures = [];
	private readonly List<Material> _ownedMaterials = [];
	private Model _worldModel;
	private readonly List<Model> _ownedModels = [];
	private readonly Dictionary<int, ModelRenderer> _switchRenderers = [];

	public override string Title => Host?.GetMapTitle( entry );

	protected override void BuildScene()
	{
		var world = JklWorld.Parse( entry.ReadBytes(), entry.InternalPath );
		float scale = Host.UnitScale;

		var root = new GameObject( true, System.IO.Path.GetFileNameWithoutExtension( entry.InternalPath ) );

		if ( Game.ActiveScene?.NavMesh is { } nav )
		{
			nav.IsEnabled = true;
			nav.AgentHeight = 64f;
			nav.AgentRadius = 16f;
			nav.AgentStepSize = 18f;
			nav.AgentMaxSlope = 40f;
			nav.GenerateLinks = true;
		}
		root.AddComponent<SithNavMeshBootstrap>();

		BuildWorldModel( world, scale, root );
		SpawnThings( world, scale, root );
		BuildSectorAmbient( world, scale, root );
		BuildWaterVolumes( world, scale, root );
		BuildLightningTraps( world, scale, root );
		JklMapPreviews.Spawn( root.Name, scale, root );

		var ambient = new GameObject( true, "Ambient Light" ) { Parent = root };
		ambient.AddComponent<AmbientLight>().Color = Color.White;
	}

	protected override void OnSceneUnloaded()
	{
		_worldModel = null;
		_ownedModels.Clear();
		_switchRenderers.Clear();
		_ownedMaterials.Clear();
		_ownedTextures.Clear();
	}

	private void BuildWorldModel( JklWorld world, float scale, GameObject root )
	{
		// Preload level colormaps declared in GEORESOURCE.
		var colormaps = new CmpPalette[world.Colormaps.Length];
		for ( int i = 0; i < world.Colormaps.Length; i++ )
		{
			if ( Host.Archives.TryFindByName( world.Colormaps[i], out var cmpEntry, "misc/cmp", "cmp" ) )
				colormaps[i] = CmpPalette.Parse( cmpEntry.ReadBytes(), cmpEntry.InternalPath );
		}

		// Preload .MAT dimensions and fallback URLs.
		var matSizes = new (int Width, int Height)[world.Materials.Length];
		for ( int i = 0; i < world.Materials.Length; i++ )
		{
			var matName = world.Materials[i]?.Name;
			matSizes[i] = string.IsNullOrEmpty( matName ) ? (64, 64) : Host.GetMaterialDimensions( matName );
		}

		// Collect animated surface FPS overrides from 00_surfanim.cog entries and mag-sealed/glass/forcefield COG surfaces.
		var surfAnimFps = new Dictionary<int, float>();
		var magSealedCogSurfaces = new HashSet<int>();
		foreach ( var cog in world.Cogs )
		{
			if ( cog.ScriptName.Equals( "00_surfanim.cog", StringComparison.OrdinalIgnoreCase ) && cog.Args.Length >= 2 )
			{
				if ( float.TryParse( cog.Args[^1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float fps ) && fps > 0f )
				{
					for ( int a = 0; a < cog.Args.Length - 1; a++ )
					{
						if ( int.TryParse( cog.Args[a], out int surfId ) && surfId >= 0 )
							surfAnimFps[surfId] = fps;
					}
				}
			}
			else if ( cog.ScriptName.Contains( "forcefield", StringComparison.OrdinalIgnoreCase ) ||
				cog.ScriptName.Contains( "breakingglass", StringComparison.OrdinalIgnoreCase ) )
			{
				for ( int a = 0; a < cog.Args.Length; a++ )
				{
					if ( int.TryParse( cog.Args[a], out int surfId ) && surfId >= 0 && surfId < world.Surfaces.Length )
						magSealedCogSurfaces.Add( surfId );
				}
			}
		}

		// Surfaces whose cel a COG flips at runtime (00_lightning.cog switch0) get their own renderer.
		var celSwitchSurfaces = new HashSet<int>();
		foreach ( var cog in world.Cogs )
		{
			if ( cog.ScriptName.Equals( "00_lightning.cog", StringComparison.OrdinalIgnoreCase ) && cog.Args.Length >= 4 &&
				int.TryParse( cog.Args[3], out int switchSurf ) && switchSurf >= 0 && switchSurf < world.Surfaces.Length )
				celSwitchSurfaces.Add( switchSurf );
		}

		var switchBatches = new Dictionary<int, (SurfaceMaterialKey Key, MeshBatch Batch)>();

		// Track which adjoin indices actually render geometry so mirror adjoins don't emit coplanar backfaces (prevents Z-fighting).
		var adjoinRendered = new bool[world.Adjoins.Length];
		for ( int i = 0; i < world.Surfaces.Length; i++ )
		{
			var sf = world.Surfaces[i];
			if ( sf is not null && (uint)sf.AdjoinIndex < (uint)adjoinRendered.Length && sf.GeometryMode is 3 or 4 )
				adjoinRendered[sf.AdjoinIndex] = true;
		}

		var batches = new Dictionary<SurfaceMaterialKey, MeshBatch>();
		var collisionVerts = new List<Vector3>();
		var collisionIndices = new List<int>();
		var collisionMaterials = new List<byte>();
		var magCollisionVerts = new List<Vector3>();
		var magCollisionIndices = new List<int>();
		var triIndices = new List<int>( 32 );
		var bounds = new BBox { Mins = float.MaxValue, Maxs = float.MinValue };

		for ( int s = 0; s < world.Sectors.Length; s++ )
		{
			var sector = world.Sectors[s];
			if ( sector is null || sector.SurfaceCount <= 0 )
				continue;

			int end = Math.Min( world.Surfaces.Length, sector.FirstSurface + sector.SurfaceCount );
			for ( int surfIdx = Math.Max( 0, sector.FirstSurface ); surfIdx < end; surfIdx++ )
			{
				var surf = world.Surfaces[surfIdx];
				if ( surf is null || surf.VertexIndices.Length < 3 )
					continue;

				bool hasAdjoin = (uint)surf.AdjoinIndex < (uint)world.Adjoins.Length;
				bool isHorizonSky = (surf.SurfaceFlags & 0x200) != 0;
				bool isCeilingSky = (surf.SurfaceFlags & 0x400) != 0;
				bool isSky = isHorizonSky || isCeilingSky;
				bool isWater = (surf.SurfaceFlags & 0x20000) != 0 || (sector.Flags & 0x2) != 0;
				bool isTranslucent = (surf.FaceFlags & 0x02) != 0 || (hasAdjoin && isWater);
				bool mirrorRendered = hasAdjoin
					&& (uint)world.Adjoins[surf.AdjoinIndex].MirrorSurface < (uint)adjoinRendered.Length
					&& adjoinRendered[world.Adjoins[surf.AdjoinIndex].MirrorSurface];
				bool isDoubleSided = !mirrorRendered && ((surf.FaceFlags & 0x01) != 0 || (hasAdjoin && surf.GeometryMode is 3 or 4));

				bool render = isSky || surf.GeometryMode is 3 or 4;
				if ( hasAdjoin && surf.GeometryMode == 0 && !isSky )
					render = false;

				bool collide = !isSky && (surf.SurfaceFlags & 0x4) != 0;
				if ( hasAdjoin )
				{
					var adj = world.Adjoins[surf.AdjoinIndex];
					// SITHSURF_ADJOIN_ALLOW_MOVEMENT = 0x2: impassable adjoins (grates, glass) still block movement.
					collide = (adj.Flags & 0x2) == 0 && (surf.SurfaceFlags & 0x4) != 0;
				}

				if ( !render && !collide )
					continue;

				int n = surf.VertexIndices.Length;
				Span<Vector3> polyPos = n <= 32 ? stackalloc Vector3[n] : new Vector3[n];
				Span<Vector2> polyUv = n <= 32 ? stackalloc Vector2[n] : new Vector2[n];
				Span<Color32> polyCol = n <= 32 ? stackalloc Color32[n] : new Color32[n];

				var (texW, texH) = (uint)surf.MaterialIndex < (uint)matSizes.Length
					? matSizes[surf.MaterialIndex]
					: (64, 64);
				float invW = 1f / Math.Max( 1, texW );
				float invH = 1f / Math.Max( 1, texH );

				var rawNormalSbox = SithMount.ToSboxDirection( surf.Normal );
				var normalSbox = rawNormalSbox.LengthSquared > 1e-6f ? rawNormalSbox.Normal : Vector3.Zero;

				for ( int i = 0; i < n; i++ )
				{
					int vi = surf.VertexIndices[i];
					var v = (uint)vi < (uint)world.Vertices.Length ? world.Vertices[vi] : Vector3.Zero;
					polyPos[i] = SithMount.ToSboxPoint( v, scale );

					int uvi = i < surf.UvIndices.Length ? surf.UvIndices[i] : -1;
					if ( (uint)uvi < (uint)world.TexCoords.Length )
					{
						var uv = world.TexCoords[uvi];
						polyUv[i] = new Vector2( uv.x * invW, uv.y * invH );
					}
					else
					{
						polyUv[i] = Vector2.Zero;
					}

					float intensity = i < surf.Intensities.Length ? surf.Intensities[i] : 0f;
					float lit = Math.Clamp( intensity + surf.ExtraLight + sector.AmbientLight + sector.ExtraLight, 0.04f, 1.0f );
					// Vertex.Color is read linearly in sith.shader; square scalar brightness to match JKDF2 gamma curve.
					float litLinear = (isSky || surf.LightingMode == 0) ? 1f : lit * lit;

					// Apply sector tint cleanly on top of scalar surface brightness.
					float r = Math.Clamp( litLinear + sector.Tint.x * 0.35f, 0f, 1f );
					float g = Math.Clamp( litLinear + sector.Tint.y * 0.35f, 0f, 1f );
					float b = Math.Clamp( litLinear + sector.Tint.z * 0.35f, 0f, 1f );
					polyCol[i] = new Color( r, g, b, 1f ).ToColor32();
				}

				if ( normalSbox.LengthSquared <= 1e-6f )
				{
					var newell = ComputeNewellNormal( polyPos );
					normalSbox = newell.LengthSquared > 1e-10f ? newell.Normal : Vector3.Up;
				}

				TriangulatePolygon( polyPos, normalSbox, reverseWinding: false, triIndices );
				if ( triIndices.Count < 3 )
					continue;

				var tris = CollectionsMarshal.AsSpan( triIndices );

				if ( render )
				{
					var kind = isHorizonSky
						? SurfaceVisualKind.HorizonSky
						: isCeilingSky
							? SurfaceVisualKind.CeilingSky
							: isTranslucent
								? SurfaceVisualKind.Translucent
								: SurfaceVisualKind.Standard;

					int cmpIdx = (uint)sector.ColormapIndex < (uint)colormaps.Length && colormaps[sector.ColormapIndex] is not null
						? sector.ColormapIndex
						: -1;
					int animFpsTenths = (!isSky && surfAnimFps.TryGetValue( surfIdx, out float animFps ) && animFps > 0f)
						? Math.Max( 1, (int)MathF.Round( animFps * 10f ) )
						: 0;

					var key = new SurfaceMaterialKey( surf.MaterialIndex, cmpIdx, kind, animFpsTenths );
					MeshBatch batch;
					if ( celSwitchSurfaces.Contains( surfIdx ) )
					{
						key = key with { AnimFpsTenths = 0 };
						batch = new MeshBatch();
						switchBatches[surfIdx] = (key, batch);
					}
					else if ( !batches.TryGetValue( key, out batch ) )
					{
						batches[key] = batch = new MeshBatch();
					}

					EmitSurfacePolygon( batch, polyPos, polyUv, polyCol, normalSbox, tris, reverseTriangles: false );
					if ( isDoubleSided )
						EmitSurfacePolygon( batch, polyPos, polyUv, polyCol, -normalSbox, tris, reverseTriangles: true );

					for ( int i = 0; i < n; i++ )
						bounds = bounds.AddPoint( polyPos[i] );
				}

				if ( collide )
				{
					var surfMatName = (uint)surf.MaterialIndex < (uint)world.Materials.Length ? world.Materials[surf.MaterialIndex]?.Name : null;
					bool isMagSealed = (surf.SurfaceFlags & 0x4000u) != 0u ||
						magSealedCogSurfaces.Contains( surfIdx ) ||
						IsGlassOrForceFieldMaterial( surfMatName );

					var targetVerts = isMagSealed ? magCollisionVerts : collisionVerts;
					var targetIndices = isMagSealed ? magCollisionIndices : collisionIndices;

					int baseIdx = targetVerts.Count;
					for ( int i = 0; i < n; i++ )
						targetVerts.Add( polyPos[i] );

					for ( int i = 0; i < tris.Length; i += 3 )
					{
						targetIndices.Add( baseIdx + tris[i] );
						targetIndices.Add( baseIdx + tris[i + 1] );
						targetIndices.Add( baseIdx + tris[i + 2] );
						if ( !isMagSealed )
							collisionMaterials.Add( FootstepSurfaceIndex( surf.SurfaceFlags ) );
					}
				}
			}
		}

		if ( batches.Count == 0 && collisionIndices.Count == 0 && magCollisionIndices.Count == 0 )
			return;

		var builder = Model.Builder.WithName( System.IO.Path.ChangeExtension( Path, ".vmdl" ) );
		var materialCache = new Dictionary<SurfaceMaterialKey, Material>();
		var fallbackMaterial = Material.Load( "materials/default.vmat" );

		foreach ( var (key, batch) in batches )
		{
			if ( batch.Indices.Count < 3 )
				continue;

			if ( !materialCache.TryGetValue( key, out var mat ) )
			{
				mat = CreateSurfaceMaterial( world, colormaps, key, fallbackMaterial );
				materialCache[key] = mat;
			}

			var renderMesh = new Mesh( mat );
			renderMesh.Bounds = batch.Bounds;
			renderMesh.CreateVertexBuffer( batch.Vertices.Count, batch.Vertices );
			renderMesh.CreateIndexBuffer( batch.Indices.Count, batch.Indices );
			builder.AddMesh( renderMesh );
		}

		if ( collisionIndices.Count >= 3 )
		{
			var colVertsArr = CollectionsMarshal.AsSpan( collisionVerts ).ToArray();
			var colIdxArr = CollectionsMarshal.AsSpan( collisionIndices ).ToArray();

			// Per-triangle physics surfaces from the JKDF2 surface flags, in FootstepSurfaceIndex order, so
			// footsteps (and anything else that reads the ground surface) know metal, water and earth floors.
			builder.AddSurface( null );
			builder.AddSurface( Surface.FindByName( "metal" ) );
			builder.AddSurface( Surface.FindByName( "water" ) );
			builder.AddSurface( Surface.FindByName( "dirt" ) );
			builder.AddCollisionMesh( colVertsArr.AsSpan(), colIdxArr.AsSpan(), CollectionsMarshal.AsSpan( collisionMaterials ) );
			builder.AddTraceMesh( colVertsArr, colIdxArr );
		}

		_worldModel = builder.Create();

		var worldGo = new GameObject( true, "World" ) { Parent = root };
		worldGo.AddComponent<ModelRenderer>().Model = _worldModel;
		if ( collisionIndices.Count >= 3 )
		{
			var collider = worldGo.AddComponent<ModelCollider>();
			collider.Model = _worldModel;
			collider.Static = true;
		}

		foreach ( var (switchSurf, (key, batch)) in switchBatches )
		{
			if ( batch.Indices.Count < 3 )
				continue;

			if ( !materialCache.TryGetValue( key, out var mat ) )
				materialCache[key] = mat = CreateSurfaceMaterial( world, colormaps, key, fallbackMaterial );

			var switchMesh = new Mesh( mat );
			switchMesh.Bounds = batch.Bounds;
			switchMesh.CreateVertexBuffer( batch.Vertices.Count, batch.Vertices );
			switchMesh.CreateIndexBuffer( batch.Indices.Count, batch.Indices );

			var switchModel = Model.Builder
				.WithName( $"{System.IO.Path.ChangeExtension( Path, null )}_switch{switchSurf}.vmdl" )
				.AddMesh( switchMesh )
				.Create();
			_ownedModels.Add( switchModel );

			var switchGo = new GameObject( true, $"SwitchSurface_{switchSurf}" ) { Parent = worldGo };
			var switchRenderer = switchGo.AddComponent<ModelRenderer>();
			switchRenderer.Model = switchModel;
			_switchRenderers[switchSurf] = switchRenderer;
		}

		if ( magCollisionIndices.Count >= 3 )
		{
			var magVertsArr = CollectionsMarshal.AsSpan( magCollisionVerts ).ToArray();
			var magIdxArr = CollectionsMarshal.AsSpan( magCollisionIndices ).ToArray();
			var magModel = Model.Builder
				.WithName( $"{System.IO.Path.ChangeExtension( Path, null )}_magsealed.vmdl" )
				.AddCollisionMesh( magVertsArr, magIdxArr )
				.AddTraceMesh( magVertsArr, magIdxArr )
				.Create();

			var magGo = new GameObject( true, "World_MagSealed" ) { Parent = worldGo };
			magGo.Tags.Add( "magsealed" );
			var magCollider = magGo.AddComponent<ModelCollider>();
			magCollider.Model = magModel;
			magCollider.Static = true;
		}
	}

	/// <summary>
	/// sithPuppet footstep priority: metal, water, puddle, earth, otherwise hard. Returns the index of the
	/// physics surface added to the world model: 0 default, 1 metal, 2 water (and puddles), 3 dirt.
	/// </summary>
	private static byte FootstepSurfaceIndex( uint surfaceFlags )
	{
		if ( (surfaceFlags & 0x10000u) != 0u )
			return 1;
		if ( (surfaceFlags & 0x160000u) != 0u )
			return 2;
		if ( (surfaceFlags & 0x80000u) != 0u )
			return 3;
		return 0;
	}

	private static bool IsGlassOrForceFieldMaterial( string matName )
	{
		if ( string.IsNullOrWhiteSpace( matName ) )
			return false;

		return matName.Contains( "glass", StringComparison.OrdinalIgnoreCase ) ||
			matName.Contains( "gls", StringComparison.OrdinalIgnoreCase ) ||
			matName.Contains( "ffield", StringComparison.OrdinalIgnoreCase ) ||
			matName.Contains( "forcefield", StringComparison.OrdinalIgnoreCase );
	}

	private Material CreateSurfaceMaterial( JklWorld world, CmpPalette[] colormaps, SurfaceMaterialKey key, Material fallback )
	{
		if ( (uint)key.MaterialIndex >= (uint)world.Materials.Length )
			return fallback;

		var matName = world.Materials[key.MaterialIndex]?.Name;
		if ( string.IsNullOrWhiteSpace( matName ) || !Host.TryResolveMaterialEntry( matName, out var matEntry ) )
			return fallback;

		Texture tex;
		if ( (uint)key.ColormapIndex < (uint)colormaps.Length && colormaps[key.ColormapIndex] is { } palette )
		{
			var matData = MatFile.Parse( matEntry.ReadBytes(), palette, matEntry.InternalPath );
			tex = Texture.CreateArray( matData.Width, matData.Height, matData.CelCount, ImageFormat.RGBA8888 )
				.WithName( $"{Path}_{key.MaterialIndex}_{key.ColormapIndex}.vtex" )
				.WithData( matData.RgbaData )
				.WithStaticUsage()
				.Finish();
			_ownedTextures.Add( tex );
		}
		else
		{
			var matUrl = Host.FindMaterialUrl( matName );
			if ( key.Kind == SurfaceVisualKind.Standard && key.AnimFpsTenths == 0 && matUrl is not null )
				return Material.Load( matUrl ) ?? fallback;

			var texUrl = System.IO.Path.ChangeExtension( matUrl, ".vtex" );
			tex = texUrl is not null ? Texture.Load( texUrl ) : null;
		}

		if ( tex is null )
			return fallback;

		if ( key.Kind is SurfaceVisualKind.HorizonSky or SurfaceVisualKind.CeilingSky )
		{
			var skyMat = Material.Create( $"{Path}_sky_{key.MaterialIndex}_{key.ColormapIndex}_{key.Kind}.vmat", "shaders/sith_sky.shader" );
			if ( skyMat is null )
				return fallback;

			skyMat.Set( "Color", tex );
			skyMat.Set( "HorizonPixelsPerRev", world.HorizonPixelsPerRev > 0f ? world.HorizonPixelsPerRev : 768f );
			skyMat.Set( "SkyOffset", key.Kind == SurfaceVisualKind.CeilingSky ? world.CeilingSkyOffset : world.HorizonSkyOffset );
			skyMat.Set( "IsCeilingSky", key.Kind == SurfaceVisualKind.CeilingSky ? 1.0f : 0.0f );
			_ownedMaterials.Add( skyMat );
			return skyMat;
		}

		var surfMat = Material.Create( $"{Path}_surf_{key.MaterialIndex}_{key.ColormapIndex}_{key.Kind}_{key.AnimFpsTenths}.vmat", "shaders/sith.shader" );
		if ( surfMat is null )
			return fallback;

		surfMat.Set( "Color", tex );
		surfMat.SetFeature( "F_VERTEX_COLOR", 1 );
		if ( key.AnimFpsTenths > 0 )
			surfMat.Set( "FramesPerSecond", key.AnimFpsTenths / 10f );
		if ( key.Kind == SurfaceVisualKind.Translucent )
		{
			surfMat.SetFeature( "F_TRANSLUCENT", 1 );
			surfMat.Attributes.Set( "translucent", 1 );
			surfMat.Set( "g_flOpacityScale", 0.55f );
		}

		_ownedMaterials.Add( surfMat );
		return surfMat;
	}

	internal static Vector3 ComputeNewellNormal( ReadOnlySpan<Vector3> pts )
	{
		Vector3 n = Vector3.Zero;
		for ( int i = 0; i < pts.Length; i++ )
		{
			var a = pts[i];
			var b = pts[(i + 1) % pts.Length];
			n.x += (a.y - b.y) * (a.z + b.z);
			n.y += (a.z - b.z) * (a.x + b.x);
			n.z += (a.x - b.x) * (a.y + b.y);
		}
		return n;
	}

	private static void TriangulatePolygon(
		ReadOnlySpan<Vector3> positions,
		Vector3 normal,
		bool reverseWinding,
		List<int> outLocalIndices )
	{
		outLocalIndices.Clear();
		int n = positions.Length;
		if ( n < 3 )
			return;

		if ( n == 3 )
		{
			bool flip = Vector3.Dot( Vector3.Cross( positions[1] - positions[0], positions[2] - positions[0] ), normal ) < 0f;
			if ( reverseWinding )
				flip = !flip;

			outLocalIndices.Add( 0 );
			outLocalIndices.Add( flip ? 2 : 1 );
			outLocalIndices.Add( flip ? 1 : 2 );
			return;
		}

		var ortho = MathF.Abs( normal.z ) < 0.9f ? Vector3.Up : Vector3.Forward;
		var uAxis = Vector3.Cross( ortho, normal ).Normal;
		var vAxis = Vector3.Cross( normal, uAxis ).Normal;

		Span<Vector2> pts2d = n <= 64 ? stackalloc Vector2[n] : new Vector2[n];
		for ( int i = 0; i < n; i++ )
			pts2d[i] = new Vector2( Vector3.Dot( positions[i], uAxis ), Vector3.Dot( positions[i], vAxis ) );

		static float Cross2D( Vector2 a, Vector2 b, Vector2 c ) =>
			(b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);

		// Compute 2D signed area to ensure the loop is CCW wrt `normal`.
		float signedArea = 0f;
		for ( int i = 0; i < n; i++ )
		{
			var a = pts2d[i];
			var b = pts2d[(i + 1) % n];
			signedArea += a.x * b.y - b.x * a.y;
		}

		Span<int> loop = n <= 64 ? stackalloc int[n] : new int[n];
		int loopLen = n;
		if ( signedArea < 0f )
		{
			for ( int i = 0; i < n; i++ )
				loop[i] = n - 1 - i;
		}
		else
		{
			for ( int i = 0; i < n; i++ )
				loop[i] = i;
		}

		// Strip duplicate and collinear vertices so ear-clipping never stalls on flat edges.
		bool stripped = true;
		while ( stripped && loopLen > 3 )
		{
			stripped = false;
			for ( int i = 0; i < loopLen; i++ )
			{
				int iPrev = loop[(i - 1 + loopLen) % loopLen];
				int iCurr = loop[i];
				int iNext = loop[(i + 1) % loopLen];
				var e1 = pts2d[iCurr] - pts2d[iPrev];
				var e2 = pts2d[iNext] - pts2d[iCurr];
				float lenProd = MathF.Sqrt( e1.LengthSquared * e2.LengthSquared );
				if ( lenProd <= 1e-8f || (MathF.Abs( Cross2D( pts2d[iPrev], pts2d[iCurr], pts2d[iNext] ) ) <= lenProd * 1e-5f && Vector2.Dot( e1, e2 ) >= 0f) )
				{
					for ( int k = i; k < loopLen - 1; k++ )
						loop[k] = loop[k + 1];
					loopLen--;
					stripped = true;
					break;
				}
			}
		}

		// Ear-clipping loop; allow a relaxed second pass without collinearity rejection if a sliver polygon stalls.
		int guard = loopLen * loopLen;
		while ( loopLen > 3 && guard-- > 0 )
		{
			bool clipped = false;
			for ( int i = 0; i < loopLen; i++ )
			{
				int iPrev = loop[(i - 1 + loopLen) % loopLen];
				int iCurr = loop[i];
				int iNext = loop[(i + 1) % loopLen];
				var a = pts2d[iPrev];
				var b = pts2d[iCurr];
				var c = pts2d[iNext];

				float area = Cross2D( a, b, c );
				if ( area <= 1e-7f )
					continue;

				float ptEps = area * 1e-6f;
				bool containsPoint = false;
				for ( int k = 0; k < loopLen; k++ )
				{
					int ik = loop[k];
					if ( ik == iPrev || ik == iCurr || ik == iNext )
						continue;

					var p = pts2d[ik];
					if ( Cross2D( a, b, p ) >= -ptEps &&
						Cross2D( b, c, p ) >= -ptEps &&
						Cross2D( c, a, p ) >= -ptEps )
					{
						containsPoint = true;
						break;
					}
				}

				if ( containsPoint )
					continue;

				AddVerifiedTriangle( positions, normal, reverseWinding, outLocalIndices, iPrev, iCurr, iNext );
				for ( int k = i; k < loopLen - 1; k++ )
					loop[k] = loop[k + 1];
				loopLen--;
				clipped = true;
				break;
			}

			if ( !clipped )
				break;
		}

		if ( loopLen == 3 )
		{
			AddVerifiedTriangle( positions, normal, reverseWinding, outLocalIndices, loop[0], loop[1], loop[2] );
		}
		else if ( loopLen > 3 )
		{
			// Fallback fan for nearly degenerate remaining vertices.
			for ( int i = 1; i < loopLen - 1; i++ )
			{
				var cross3 = Vector3.Cross( positions[loop[i]] - positions[loop[0]], positions[loop[i + 1]] - positions[loop[0]] );
				if ( cross3.LengthSquared > 1e-10f )
					AddVerifiedTriangle( positions, normal, reverseWinding, outLocalIndices, loop[0], loop[i], loop[i + 1] );
			}
		}
	}

	private static void AddVerifiedTriangle(
		ReadOnlySpan<Vector3> positions,
		Vector3 normal,
		bool reverseWinding,
		List<int> outLocalIndices,
		int i0,
		int i1,
		int i2 )
	{
		bool flip = Vector3.Dot( Vector3.Cross( positions[i1] - positions[i0], positions[i2] - positions[i0] ), normal ) < 0f;
		if ( reverseWinding )
			flip = !flip;

		outLocalIndices.Add( i0 );
		outLocalIndices.Add( flip ? i2 : i1 );
		outLocalIndices.Add( flip ? i1 : i2 );
	}

	private static void EmitSurfacePolygon(
		MeshBatch batch,
		ReadOnlySpan<Vector3> positions,
		ReadOnlySpan<Vector2> uvs,
		ReadOnlySpan<Color32> colors,
		Vector3 normal,
		ReadOnlySpan<int> triIndices,
		bool reverseTriangles )
	{
		int t0 = triIndices[0], t1 = triIndices[1], t2 = triIndices[2];
		var tangent = SithMount.ComputeTangent( positions[t0], positions[t1], positions[t2], uvs[t0], uvs[t1], uvs[t2], normal );
		int baseIdx = batch.Vertices.Count;

		for ( int i = 0; i < positions.Length; i++ )
		{
			batch.Vertices.Add( new Vertex( positions[i], normal, tangent, new Vector4( uvs[i].x, uvs[i].y, 0f, 0f ) )
			{
				Color = colors[i]
			} );
			batch.Bounds = batch.Bounds.AddPoint( positions[i] );
		}

		for ( int i = 0; i < triIndices.Length; i += 3 )
		{
			batch.Indices.Add( baseIdx + triIndices[i] );
			batch.Indices.Add( baseIdx + triIndices[reverseTriangles ? i + 2 : i + 1] );
			batch.Indices.Add( baseIdx + triIndices[reverseTriangles ? i + 1 : i + 2] );
		}
	}

	private void SpawnThings( JklWorld world, float scale, GameObject root )
	{
		var thingsGo = new GameObject( true, "Things" ) { Parent = root };
		var spawnedThings = new Dictionary<int, (JklThing Thing, GameObject Go)>();

		foreach ( var thing in world.Things )
		{
			var transform = SithMount.ToSboxTransform( SithMatrix34.Build( thing.Rotation, thing.Position ), scale );

			if ( thing.TemplateName.Equals( "walkplayer", StringComparison.OrdinalIgnoreCase ) ||
				thing.Type.Equals( "player", StringComparison.OrdinalIgnoreCase ) )
			{
				var spawn = new GameObject( true, $"SpawnPoint ({thing.Index})" )
				{
					Parent = thingsGo,
					WorldPosition = transform.Position,
					WorldRotation = transform.Rotation
				};
				spawn.AddComponent<SpawnPoint>();
				continue;
			}

			if ( thing.Type.Equals( "actor", StringComparison.OrdinalIgnoreCase ) )
			{
				if ( TrySpawnJklActor( thing, transform, scale, thingsGo ) is { } actorGo )
					spawnedThings[thing.Index] = (thing, actorGo);
				continue;
			}

			if ( thing.Type.Equals( "weapon", StringComparison.OrdinalIgnoreCase ) )
				continue;

			if ( thing.Type.Equals( "item", StringComparison.OrdinalIgnoreCase ) &&
				TrySpawnJklPickup( thing, transform, thingsGo ) is { } pickupGo )
			{
				spawnedThings[thing.Index] = (thing, pickupGo);
				continue;
			}

			if ( !string.IsNullOrWhiteSpace( thing.Model3d ) && Host.FindModelUrl( thing.Model3d ) is { } modelUrl )
			{
				var model = Model.Load( modelUrl );
				if ( model is null || model.IsError )
					continue;

				var go = new GameObject( true, $"{thing.Name}_{thing.Index}" )
				{
					Parent = thingsGo,
					WorldPosition = transform.Position,
					WorldRotation = transform.Rotation
				};

				go.AddComponent<ModelRenderer>().Model = model;
				bool spins = thing.AngVel.LengthSquared > 0.001f;
				if ( thing.Collide != 0 && !thing.Type.Equals( "item", StringComparison.OrdinalIgnoreCase ) )
				{
					var col = go.AddComponent<ModelCollider>();
					col.Model = model;
					col.Static = !spins;
				}

				if ( spins )
				{
					var spinner = go.AddComponent<SithSpinner>();
					spinner.AngularVelocity = new Angles( thing.AngVel.x, thing.AngVel.y, thing.AngVel.z );
				}

				if ( !string.IsNullOrWhiteSpace( thing.Cog ) &&
					(thing.Cog.Contains( "actor_cr", StringComparison.OrdinalIgnoreCase ) ||
					thing.Cog.Contains( "breakinglamp", StringComparison.OrdinalIgnoreCase ) ||
					thing.Cog.Contains( "neonsign", StringComparison.OrdinalIgnoreCase )) )
				{
					var brk = go.GetOrAddComponent<SithBreakable>();
					brk.BreakSoundUrl = Host.FindSoundUrl( "00electrexplo01.wav" );
				}

				spawnedThings[thing.Index] = (thing, go);
			}
			else if ( thing.Light > 0f && thing.TemplateName.StartsWith( "light", StringComparison.OrdinalIgnoreCase ) )
			{
				var lightGo = new GameObject( true, $"{thing.Name}_{thing.Index}" )
				{
					Parent = thingsGo,
					WorldPosition = transform.Position
				};
				var point = lightGo.AddComponent<PointLight>();
				point.Radius = Math.Clamp( thing.Light * scale * 0.75f, 96f, 512f );
				point.LightColor = Color.White * Math.Clamp( thing.Light * 0.6f, 0.2f, 1.2f );
			}
		}

		WireWorldCogs( world, spawnedThings, scale, thingsGo );
	}

	/// <summary>
	/// Spawns a placed .JKL powerup as the same pickup the catalog prefabs build (SithPowerup + SithPickupMotion),
	/// carrying the level's multiplayer respawn interval. Unknown item models fall back to plain scenery.
	/// </summary>
	private GameObject TrySpawnJklPickup( JklThing thing, Transform worldTx, GameObject parent )
	{
		var def = SithItemPrefabLoader.FindPowerupDefForModel( thing.Model3d );
		if ( def is null || Host.FindModelUrl( def.Model3do ) is not { } modelUrl )
			return null;

		var model = Model.Load( modelUrl );
		if ( model is null || model.IsError )
			return null;

		// Each placed pickup is its own network object, exactly like one spawned from the pickup prefab, so the
		// Tool Gun (which works on network roots) selects, edits and removes it on its own.
		var go = new GameObject( true, def.Title )
		{
			Parent = parent,
			WorldPosition = worldTx.Position,
			WorldRotation = Rotation.FromYaw( worldTx.Rotation.Yaw() ),
			NetworkMode = NetworkMode.Object
		};

		SithItemPrefabLoader.BuildItemIntoGameObject( Host, go, def, model, thing.Respawn );
		return go;
	}

	private GameObject TrySpawnJklActor(JklThing thing, Transform worldTx, float scale, GameObject parent )
	{
		// Skip disabled (0x10), invisible (0x80000), or NoMedium (0x2000) actors on default SP map load.
		if ( (thing.ThingFlags & 0x82010u) != 0u )
			return null;

		SithActorTemplate tpl = null;
		Host?.Templates?.TryGetActor( thing.TemplateName, out tpl );

		string model3do = !string.IsNullOrWhiteSpace( thing.Model3d ) ? thing.Model3d : tpl?.Model3do;
		if ( string.IsNullOrWhiteSpace( model3do ) || model3do.Equals( "none", StringComparison.OrdinalIgnoreCase ) )
			return null;

		var modelUrl = Host?.FindModelUrl( model3do );
		if ( string.IsNullOrWhiteSpace( modelUrl ) || Model.Load( modelUrl ) is not { IsError: false } model )
			return null;

		var matched = SithNpcPrefabLoader.FindRosterDefForTemplate( thing.TemplateName, model3do );
		var tplLow = (thing.TemplateName ?? string.Empty).ToLowerInvariant();
		bool isDarkJedi = tplLow is "yun" or "yun2" or "boc" or "maw" or "gorc" or "pic" or "sariss" or "jerec";
		bool isSwimmer = tplLow is "sucker" or "octopus" || (tpl is not null && tpl.BasedOn.Equals( "_swimactor", StringComparison.OrdinalIgnoreCase ));
		bool isCivilianOrDroid = tpl is not null &&
			(tpl.BasedOn.Equals( "_civilian", StringComparison.OrdinalIgnoreCase ) ||
			 tpl.BasedOn.Equals( "_droidactor", StringComparison.OrdinalIgnoreCase )) ||
			tplLow is "man1" or "man2" or "woman1" or "woman2" or "ug" or "ugsit" or "8t88" or "powerdroid" or "powerdroid45" or "r2" or "r5" or "mousebot" or "seethreepio";
		bool isImperial = tplLow.StartsWith( "stormtroop" ) || tplLow.StartsWith( "iofficer" ) ||
			tplLow.StartsWith( "icommand" ) || tplLow.Contains( "turret" ) || tplLow == "atst" ||
			tplLow is "probedroid" or "remote" or "robotsentry" or "20storm" or "rstorm";

		string faction = matched?.Faction ?? (isDarkJedi ? "sith_darkjedi" : isCivilianOrDroid ? "sith_neutral" : isImperial ? "sith_imperial" : "sith_mercenary");
		var archetype = matched?.Archetype ?? (isDarkJedi ? SithAiArchetype.DarkJedi : isCivilianOrDroid ? SithAiArchetype.Passive : SithAiArchetype.Ranged);
		bool hostile = matched?.HostileToPlayers ?? !isCivilianOrDroid;

		float radius = matched?.CapsuleRadius ?? Math.Clamp( (tpl?.Size ?? 0.065f) * scale * 0.62f, 12f, 42f );
		float height = matched?.CapsuleHeight ?? Math.Clamp( model.Bounds.Size.z, 24f, 180f );
		bool isFlying = matched?.IsFlying ?? (tpl?.IsFlying == true);
		bool isImmobile = matched?.IsImmobile ?? (tpl?.IsImmobile == true);
		float hoverHeight = matched?.HoverHeight ?? (isSwimmer ? 0f : 60f);

		var def = new SithNpcDef(
			Id: tplLow,
			Title: matched?.Title ?? thing.TemplateName,
			Model3do: model3do,
			Faction: faction,
			ActorTemplate: thing.TemplateName,
			WalkSpeed: matched?.WalkSpeed ?? 120f,
			RunSpeed: matched?.RunSpeed ?? 240f,
			CapsuleRadius: radius,
			CapsuleHeight: height,
			Health: thing.Health > 0f ? thing.Health : (tpl?.Health ?? matched?.Health ?? 50f),
			Archetype: archetype,
			AiFile: !string.IsNullOrWhiteSpace( thing.AiClass ) ? thing.AiClass : (tpl?.AiClass ?? matched?.AiFile),
			PuppetFile: !string.IsNullOrWhiteSpace( thing.Puppet ) ? thing.Puppet : (tpl?.Puppet ?? matched?.PuppetFile),
			SoundClass: !string.IsNullOrWhiteSpace( thing.SoundClass ) ? thing.SoundClass : (tpl?.SoundClass ?? matched?.SoundClass),
			CogProfile: !string.IsNullOrWhiteSpace( thing.Cog ) ? thing.Cog : (tpl?.Cog ?? matched?.CogProfile),
			HostileToPlayers: hostile,
			IsFlying: isFlying,
			HoverHeight: hoverHeight,
			IsImmobile: isImmobile,
			IsSwimmer: isSwimmer );

		// In .JKL, thing.Position sits at the actor's mesh origin; drop root Z by model.Bounds.Mins.z so feet land on the floor.
		var footOffset = Vector3.Up * (isFlying || isImmobile ? 0f : model.Bounds.Mins.z);
		// Leave NetworkMode at scene default (matching SithDoor/SithElevator) so MapInstance & SceneLoader activate OnStart cleanly.
		var actorGo = new GameObject( true, $"{thing.TemplateName}_{thing.Index}" )
		{
			Parent = parent,
			WorldPosition = worldTx.Position + footOffset,
			WorldRotation = Rotation.FromYaw( worldTx.Rotation.Yaw() )
		};

		var npc = SithNpcPrefabLoader.BuildActorIntoGameObject( Host, actorGo, def, tpl, model, startSleeping: true );
		if ( thing.Health > 0f )
		{
			npc.Health = thing.Health;
			npc.MaxHealth = thing.Health;
			npc.EditableMaxHealth = thing.Health;
		}

		// Wire retail .JKL frame waypoints into SithNpcPatrol!
		if ( thing.Frames.Count >= 2 )
		{
			var patrol = actorGo.AddComponent<SithNpcPatrol>();
			foreach ( var f in thing.Frames )
			{
				var ftx = SithMount.ToSboxTransform( SithMatrix34.Build( f.Rotation, f.Position ), scale );
				patrol.Waypoints.Add( ftx.Position + footOffset );
				patrol.WaypointRotations.Add( Rotation.FromYaw( ftx.Rotation.Yaw() ) );
			}
		}

		return actorGo;
	}

	private void WireWorldCogs(
		JklWorld world,
		Dictionary<int, (JklThing Thing, GameObject Go)> spawnedThings,
		float scale,
		GameObject thingsGo )
	{
		if ( world.Cogs.Count == 0 )
			return;

		var thingsById = new Dictionary<int, JklThing>( world.Things.Count );
		foreach ( var t in world.Things )
			thingsById[t.Index] = t;

		string switchSnd = Host.FindSoundUrl( "set_hi2.wav" );
		string elevCallSnd = Host.FindSoundUrl( "beep2.wav" ) ?? switchSnd;
		string breakLampSnd = Host.FindSoundUrl( "00electrexplo01.wav" );
		var createdSwitches = new HashSet<int>();
		var spawnedMusic = false;

		var floats = new List<float>( 8 );
		foreach ( var cog in world.Cogs )
		{
			var script = cog.ScriptName;
			floats.Clear();
			foreach ( var a in cog.Args )
			{
				if ( a.Contains( '.' ) && float.TryParse( a, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float fv ) )
					floats.Add( fv );
			}

			if ( script.Contains( "door", StringComparison.OrdinalIgnoreCase ) )
			{
				var doors = new List<SithDoor>();
				float rawSpeed = floats.Count >= 1 && floats[0] > 0f ? floats[0] : 8f;
				float sleepTime = floats.Count >= 2 && floats[1] > 0f ? floats[1] : 2f;

				bool isDoorSwitch = script.Equals( "00_doorswitch.cog", StringComparison.OrdinalIgnoreCase );
				bool isCargoDoors = script.Equals( "01_cargodoors.cog", StringComparison.OrdinalIgnoreCase );
				int startArg = isCargoDoors ? 1 : 0;
				int endArg = isDoorSwitch ? Math.Min( 4, cog.Args.Length ) : cog.Args.Length;

				for ( int i = startArg; i < endArg; i++ )
				{
					if ( cog.Args[i].Contains( '.' ) || !int.TryParse( cog.Args[i], out int id ) )
						continue;
					if ( !spawnedThings.TryGetValue( id, out var entry ) || entry.Thing.Frames.Count < 2 )
						continue;

					if ( entry.Go.Components.Get<SithDoor>() is { } existingDoor )
					{
						doors.Add( existingDoor );
						continue;
					}

					if ( entry.Go.Components.Get<ModelCollider>() is { } col )
						col.Static = false;

					// Exclude closed JKDF2 doors from NavMesh baking so NPCs can path through doorways and trigger OpenDoors.
					entry.Go.Tags.Add( "nonav" );

					var (startUrl, moveUrl, stopUrl, moveVol) = ResolveFoleySounds( entry.Thing.SoundClass, "med_door.snd" );
					var door = entry.Go.AddComponent<SithDoor>();
					foreach ( var f in entry.Thing.Frames )
						door.Frames.Add( SithMount.ToSboxTransform( SithMatrix34.Build( f.Rotation, f.Position ), scale ) );
					door.MoveSpeed = rawSpeed * scale * 0.1f;
					door.SleepTime = sleepTime;
					door.AutoOpenProximity = script.Contains( "autodoor", StringComparison.OrdinalIgnoreCase );
					door.StartSoundUrl = startUrl;
					door.MoveSoundUrl = moveUrl;
					door.StopSoundUrl = stopUrl;
					door.MoveSoundVolume = moveVol;
					doors.Add( door );
				}

				if ( doors.Count > 1 )
				{
					foreach ( var d in doors )
						d.LinkedDoors = doors;
				}

				if ( doors.Count > 0 )
				{
					if ( isDoorSwitch )
					{
						for ( int i = 4; i < Math.Min( 6, cog.Args.Length ); i++ )
							TrySpawnSwitch( cog.Args[i], doors, null, switchSnd );
					}
					else if ( isCargoDoors && cog.Args.Length >= 1 )
					{
						TrySpawnSwitch( cog.Args[0], doors, null, switchSnd );
					}
				}
			}
			else if ( script.Contains( "aiframepatrol", StringComparison.OrdinalIgnoreCase ) && cog.Args.Length >= 3 )
			{
				// Retail 00_AIFramePatrol.cog: args[2]=patrollerId, floats=[patrolSpeed, framePause, routeStyle, numFrames, maxPause].
				if ( int.TryParse( cog.Args[2], out int actorId ) &&
					spawnedThings.TryGetValue( actorId, out var actorEntry ) &&
					actorEntry.Go.Components.Get<SithNpcPatrol>() is { } patrol )
				{
					if ( floats.Count >= 1 && floats[0] > 0f ) patrol.PatrolSpeed = floats[0];
					if ( floats.Count >= 2 ) patrol.FramePause = floats[1];
					if ( floats.Count >= 3 ) patrol.RouteStyle = (int)MathF.Round( floats[2] );
					if ( floats.Count >= 5 && floats[4] > 0f ) patrol.MaxPause = floats[4];
				}
			}
			else if ( script.Contains( "elev", StringComparison.OrdinalIgnoreCase ) ||
				script.Contains( "funicular", StringComparison.OrdinalIgnoreCase ) )
			{
				float startWait = 0.25f;
				float sleepTime = 2f;
				float rawSpeed = 4f;

				if ( script.Contains( "elevcall", StringComparison.OrdinalIgnoreCase ) && floats.Count >= 1 )
				{
					rawSpeed = floats[0] > 0f ? floats[0] : 5f;
				}
				else if ( script.Contains( "funicular", StringComparison.OrdinalIgnoreCase ) && floats.Count >= 2 )
				{
					rawSpeed = floats[1] > 0f ? floats[1] : floats[0];
					if ( floats.Count >= 4 && floats[3] > 0f )
						sleepTime = floats[3];
				}
				else if ( floats.Count >= 3 )
				{
					startWait = floats[0] >= 0f ? floats[0] : 0.25f;
					sleepTime = floats[1] > 0f ? floats[1] : 2f;
					rawSpeed = floats[2] > 0f ? floats[2] : 4f;
				}
				else if ( floats.Count >= 1 && floats[0] > 0f )
				{
					rawSpeed = floats[0];
				}

				var elevs = new List<SithElevator>();
				var excludedArgIdx = GetElevatorSwitchArgIndices( script );

				for ( int i = 0; i < cog.Args.Length; i++ )
				{
					if ( excludedArgIdx.Contains( i ) || cog.Args[i].Contains( '.' ) || !int.TryParse( cog.Args[i], out int id ) )
						continue;
					if ( !spawnedThings.TryGetValue( id, out var entry ) || entry.Thing.Frames.Count < 2 )
						continue;
					if ( entry.Go.Components.Get<SithDoor>() is not null )
						continue;

					if ( entry.Go.Components.Get<SithElevator>() is { } existingElev )
					{
						elevs.Add( existingElev );
						continue;
					}

					if ( entry.Go.Components.Get<ModelCollider>() is { } col )
						col.Static = false;

					// Exclude closed JKDF2 doors from NavMesh baking so NPCs can path through doorways and trigger OpenDoors.
					entry.Go.Tags.Add( "nonav" );

					var (startUrl, moveUrl, stopUrl, moveVol) = ResolveFoleySounds( entry.Thing.SoundClass, "med_elev.snd" );
					var elev = entry.Go.AddComponent<SithElevator>();
					foreach ( var f in entry.Thing.Frames )
						elev.Frames.Add( SithMount.ToSboxTransform( SithMatrix34.Build( f.Rotation, f.Position ), scale ) );
					elev.MoveSpeed = rawSpeed * scale * 0.1f;
					elev.StartWait = startWait;
					elev.SleepTime = sleepTime;
					elev.AutoTriggerOnStand = !script.Contains( "elevcall", StringComparison.OrdinalIgnoreCase );
					elev.StartSoundUrl = startUrl;
					elev.MoveSoundUrl = moveUrl;
					elev.StopSoundUrl = stopUrl;
					elev.MoveSoundVolume = moveVol;
					elevs.Add( elev );
				}

				if ( elevs.Count > 0 )
				{
					var elevBtnSnd = script.Contains( "elevcall", StringComparison.OrdinalIgnoreCase ) ? elevCallSnd : switchSnd;
					foreach ( int swArg in excludedArgIdx )
					{
						if ( swArg < cog.Args.Length )
							TrySpawnSwitch( cog.Args[swArg], null, elevs, elevBtnSnd );
					}
				}
			}
			else if ( script.Equals( "00_breakinglamp.cog", StringComparison.OrdinalIgnoreCase ) &&
				cog.Args.Length >= 1 &&
				int.TryParse( cog.Args[0], out int lampId ) &&
				spawnedThings.TryGetValue( lampId, out var lampEntry ) )
			{
				var brk = lampEntry.Go.GetOrAddComponent<SithBreakable>();
				brk.BreakSoundUrl = breakLampSnd;
			}
			else if ( script.Equals( "00_playambient.cog", StringComparison.OrdinalIgnoreCase ) )
			{
				string wavName = cog.Args.FirstOrDefault( a => a.EndsWith( ".wav", StringComparison.OrdinalIgnoreCase ) );
				string sndUrl = Host.FindSoundUrl( wavName );
				if ( string.IsNullOrWhiteSpace( sndUrl ) )
					continue;

				float minRadius = floats.Count >= 1 && floats[0] > 0f ? floats[0] * scale : 0f;
				float maxRadius = floats.Count >= 2 && floats[1] > 0f ? floats[1] * scale : 2400f;
				float volume = floats.Count >= 3 && floats[2] > 0f ? floats[2] : 1f;

				for ( int i = 0; i < Math.Min( 8, cog.Args.Length ); i++ )
				{
					if ( !int.TryParse( cog.Args[i], out int posId ) || posId < 0 )
						continue;
					if ( !thingsById.TryGetValue( posId, out var soundThing ) )
						continue;

					var ambPos = SithMount.ToSboxPoint( soundThing.Position, scale );
					var ambGo = new GameObject( true, $"AmbientSound ({cog.Index}_{i})" )
					{
						Parent = thingsGo,
						WorldPosition = ambPos
					};
					var amb = ambGo.AddComponent<SithAmbientSound>();
					amb.SoundUrl = sndUrl;
					amb.MinRadius = minRadius;
					amb.MaxRadius = maxRadius;
					amb.BaseVolume = volume;
					amb.Directionless = true;
				}
			}
			else if ( !spawnedMusic &&
				script.Contains( "soundtrack", StringComparison.OrdinalIgnoreCase ) &&
				cog.Args.Length >= 3 &&
				int.TryParse( cog.Args[0], out int startTrack ) &&
				int.TryParse( cog.Args[1], out int endTrack ) &&
				int.TryParse( cog.Args[2], out int loopTo ) )
			{
				if ( endTrack < startTrack )
					endTrack = startTrack;

				var trackUrls = new List<string>();
				for ( int t = startTrack; t <= Math.Min( endTrack, startTrack + 32 ); t++ )
				{
					if ( Host.FindMusicUrl( t ) is { } musicUrl )
						trackUrls.Add( musicUrl );
				}

				if ( trackUrls.Count > 0 )
				{
					var musicGo = new GameObject( true, "LevelMusic" ) { Parent = thingsGo };
					var player = musicGo.AddComponent<SithMusicPlayer>();
					player.TrackUrls = trackUrls;
					player.LoopIndex = Math.Clamp( loopTo - startTrack, 0, trackUrls.Count - 1 );
					spawnedMusic = true;
				}
			}
		}

		void TrySpawnSwitch( string arg, List<SithDoor> doors, List<SithElevator> elevs, string snd )
		{
			if ( arg.Contains( '.' ) || !int.TryParse( arg, out int surfIdx ) || surfIdx < 0 || surfIdx >= world.Surfaces.Length )
				return;
			if ( !createdSwitches.Add( surfIdx ) )
				return;

			SpawnSwitchAtSurface( world, surfIdx, scale, thingsGo, doors, elevs, snd );
		}
	}

	private (string StartUrl, string MoveUrl, string StopUrl, float MoveVol) ResolveFoleySounds( string soundClass, string fallbackClass )
	{
		var snd = Host.FindSoundClass( soundClass ) ?? Host.FindSoundClass( fallbackClass );
		if ( snd is null )
			return (null, null, null, 1f);

		return (
			Host.FindSoundUrl( snd.StartMove?.WavFile ),
			Host.FindSoundUrl( snd.Moving?.WavFile ),
			Host.FindSoundUrl( snd.StopMove?.WavFile ),
			snd.Moving?.Volume ?? 1f
		);
	}

	private static int[] GetElevatorSwitchArgIndices( string script )
	{
		if ( script.Equals( "00_elev_switch.cog", StringComparison.OrdinalIgnoreCase ) )
			return [3];
		if ( script.Equals( "00_elevcall.cog", StringComparison.OrdinalIgnoreCase ) )
			return [0, 1, 2];
		if ( script.Equals( "01_funiculara.cog", StringComparison.OrdinalIgnoreCase ) )
			return [1, 2];
		if ( script.Equals( "01_funicularb.cog", StringComparison.OrdinalIgnoreCase ) )
			return [1];
		if ( script.Equals( "01_red_elev.cog", StringComparison.OrdinalIgnoreCase ) ||
			script.Equals( "01_cargoelev1.cog", StringComparison.OrdinalIgnoreCase ) ||
			script.Equals( "01_cargoelev2.cog", StringComparison.OrdinalIgnoreCase ) )
		{
			return [0];
		}

		return [];
	}

	private static void SpawnSwitchAtSurface(
		JklWorld world,
		int surfIdx,
		float scale,
		GameObject parent,
		List<SithDoor> doors,
		List<SithElevator> elevs,
		string pressSoundUrl )
	{
		var surf = world.Surfaces[surfIdx];
		if ( surf is null || surf.VertexIndices.Length == 0 )
			return;

		var bounds = new BBox { Mins = float.MaxValue, Maxs = float.MinValue };
		var sum = Vector3.Zero;
		int count = 0;

		foreach ( int vi in surf.VertexIndices )
		{
			if ( (uint)vi >= (uint)world.Vertices.Length )
				continue;

			var pt = SithMount.ToSboxPoint( world.Vertices[vi], scale );
			bounds = bounds.AddPoint( pt );
			sum += pt;
			count++;
		}

		if ( count == 0 )
			return;

		var center = sum / count;
		var size = bounds.Size;
		var boxSize = new Vector3(
			Math.Clamp( size.x, 20f, 72f ),
			Math.Clamp( size.y, 20f, 72f ),
			Math.Clamp( size.z, 20f, 72f )
		);

		var swGo = new GameObject( true, $"Switch_{surfIdx}" )
		{
			Parent = parent,
			WorldPosition = center
		};

		var box = swGo.AddComponent<BoxCollider>();
		box.Scale = boxSize;
		box.IsTrigger = true;

		var sw = swGo.AddComponent<SithSwitch>();
		if ( doors is not null )
			sw.TargetDoors = [.. doors];
		if ( elevs is not null )
			sw.TargetElevators = [.. elevs];
		sw.PressSoundUrl = pressSoundUrl;
	}

	/// <summary>
	/// Sith sectors are convex: collects a sector's unique corner points, bounds, centroid and inward planes.
	/// </summary>
	private static bool TryBuildSectorHull(
		JklWorld world,
		JklSector sector,
		float scale,
		List<Vector3> points,
		out BBox bounds,
		out Vector3 centroid,
		out List<Vector3> normals,
		out List<float> distances )
	{
		points.Clear();
		bounds = new BBox { Mins = float.MaxValue, Maxs = float.MinValue };
		centroid = Vector3.Zero;
		normals = [];
		distances = [];

		int first = Math.Max( 0, sector.FirstSurface );
		int end = Math.Min( world.Surfaces.Length, sector.FirstSurface + sector.SurfaceCount );

		for ( int surfIdx = first; surfIdx < end; surfIdx++ )
		{
			var surf = world.Surfaces[surfIdx];
			if ( surf is null )
				continue;

			foreach ( int vi in surf.VertexIndices )
			{
				if ( (uint)vi >= (uint)world.Vertices.Length )
					continue;

				var pt = SithMount.ToSboxPoint( world.Vertices[vi], scale );
				bool duplicate = false;
				foreach ( var existing in points )
				{
					if ( existing.DistanceSquared( pt ) < 0.01f )
					{
						duplicate = true;
						break;
					}
				}

				if ( duplicate )
					continue;

				points.Add( pt );
				bounds = bounds.AddPoint( pt );
				centroid += pt;
			}
		}

		if ( points.Count < 4 )
			return false;

		centroid /= points.Count;

		for ( int surfIdx = first; surfIdx < end; surfIdx++ )
		{
			var surf = world.Surfaces[surfIdx];
			if ( surf is null || surf.VertexIndices.Length < 3 || (uint)surf.VertexIndices[0] >= (uint)world.Vertices.Length )
				continue;

			var normal = SithMount.ToSboxDirection( surf.Normal );
			if ( normal.LengthSquared <= 1e-6f )
				continue;

			normal = normal.Normal;
			float dist = Vector3.Dot( normal, SithMount.ToSboxPoint( world.Vertices[surf.VertexIndices[0]], scale ) );

			// Surface normals face into their sector; flip any stray one so the centroid is always inside.
			if ( Vector3.Dot( normal, centroid ) - dist < 0f )
			{
				normal = -normal;
				dist = -dist;
			}

			normals.Add( normal );
			distances.Add( dist );
		}

		return normals.Count >= 4;
	}

	/// <summary>
	/// 00_lightning.cog (ghost0, ghost1, ghost2, switch0, zapsector): a switch surface arms lightning emitters
	/// that zap whoever stands in the trap sector.
	/// </summary>
	private void BuildLightningTraps( JklWorld world, float scale, GameObject root )
	{
		var points = new List<Vector3>();
		var thingsById = new Dictionary<int, JklThing>();
		foreach ( var t in world.Things )
			thingsById[t.Index] = t;

		foreach ( var cog in world.Cogs )
		{
			if ( !cog.ScriptName.Equals( "00_lightning.cog", StringComparison.OrdinalIgnoreCase ) || cog.Args.Length < 5 )
				continue;

			if ( !int.TryParse( cog.Args[3], out int surfIdx ) || (uint)surfIdx >= (uint)world.Surfaces.Length ||
				!int.TryParse( cog.Args[4], out int sectorIdx ) || (uint)sectorIdx >= (uint)world.Sectors.Length )
				continue;

			var surf = world.Surfaces[surfIdx];
			var sector = world.Sectors[sectorIdx];
			if ( surf is null || surf.VertexIndices.Length == 0 || sector is null ||
				!TryBuildSectorHull( world, sector, scale, points, out var bounds, out _, out var normals, out var distances ) )
				continue;

			var surfBounds = new BBox { Mins = float.MaxValue, Maxs = float.MinValue };
			foreach ( int vi in surf.VertexIndices )
			{
				if ( (uint)vi < (uint)world.Vertices.Length )
					surfBounds = surfBounds.AddPoint( SithMount.ToSboxPoint( world.Vertices[vi], scale ) );
			}

			var go = new GameObject( true, $"LightningTrap_{cog.Index}" )
			{
				Parent = root,
				WorldPosition = surfBounds.Center
			};

			var size = surfBounds.Size;
			var box = go.AddComponent<BoxCollider>();
			box.Scale = new Vector3( Math.Clamp( size.x, 20f, 72f ), Math.Clamp( size.y, 20f, 72f ), Math.Clamp( size.z, 20f, 72f ) );
			box.IsTrigger = true;

			var trap = go.AddComponent<SithLightningTrap>();
			trap.SectorIndex = sectorIdx;
			trap.BoundsMins = bounds.Mins;
			trap.BoundsMaxs = bounds.Maxs;
			trap.PlaneNormals = normals;
			trap.PlaneDistances = distances;
			trap.SwitchRenderer = _switchRenderers.GetValueOrDefault( surfIdx );
			trap.ButtonSoundUrl = Host.FindSoundUrl( "Activate04.wav" );
			trap.FireSoundUrl = Host.FindSoundUrl( "LTSaberHit05.wav" );
			trap.BoltModelUrl = Host.FindModelUrl( "ligt2.3do" );
			trap.Range = 1.5f * scale;

			for ( int a = 0; a < 3; a++ )
			{
				if ( !int.TryParse( cog.Args[a], out int ghostIdx ) || !thingsById.TryGetValue( ghostIdx, out var ghost ) )
					continue;

				var tx = SithMount.ToSboxTransform( SithMatrix34.Build( ghost.Rotation, ghost.Position ), scale );
				trap.EmitterPositions.Add( tx.Position );
				trap.EmitterRotations.Add( tx.Rotation );
			}
		}
	}

	/// <summary>
	/// Turns every underwater sector (sector flag 0x2) into a SithWaterVolume with a "water" hull trigger.
	/// Sith sectors are convex, so the sector's own surfaces are the exact water boundary, surface included.
	/// </summary>
	private static void BuildWaterVolumes( JklWorld world, float scale, GameObject root )
	{
		GameObject waterRoot = null;
		var points = new List<Vector3>();

		foreach ( var sector in world.Sectors )
		{
			if ( sector is null || sector.SurfaceCount <= 0 || (sector.Flags & 0x2) == 0 )
				continue;

			if ( !TryBuildSectorHull( world, sector, scale, points, out var bounds, out var centroid, out var normals, out var distances ) )
				continue;

			if ( waterRoot is null )
			{
				waterRoot = new GameObject( true, "Water" ) { Parent = root };
				// Infinite volume: SithUnderwaterView decides per camera whether it is inside a water sector.
				var postVolume = waterRoot.AddComponent<PostProcessVolume>();
				postVolume.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
				postVolume.BlendDistance = 0f;
				waterRoot.AddComponent<SithUnderwaterView>();
			}

			var go = new GameObject( true, $"WaterSector_{sector.Index}" )
			{
				Parent = waterRoot,
				WorldPosition = centroid
			};
			go.Tags.Add( "water" );

			var hull = go.AddComponent<HullCollider>();
			hull.Type = HullCollider.PrimitiveType.Points;
			hull.Points = points.Select( p => p - centroid ).ToList();
			hull.IsTrigger = true;
			hull.Static = true;

			var volume = go.AddComponent<SithWaterVolume>();
			volume.SectorIndex = sector.Index;
			volume.Tint = sector.Tint;
			volume.BoundsMins = bounds.Mins;
			volume.BoundsMaxs = bounds.Maxs;
			volume.PlaneNormals = normals;
			volume.PlaneDistances = distances;
		}
	}

	private void BuildSectorAmbient( JklWorld world, float scale, GameObject root )
	{
		var zones = new List<SectorAudioZone>();
		foreach ( var sector in world.Sectors )
		{
			if ( sector is null || sector.SurfaceCount <= 0 || string.IsNullOrWhiteSpace( sector.AmbientSound ) )
				continue;

			string sndUrl = Host.FindSoundUrl( sector.AmbientSound );
			if ( string.IsNullOrWhiteSpace( sndUrl ) )
				continue;

			var bounds = new BBox { Mins = float.MaxValue, Maxs = float.MinValue };
			bool any = false;
			int end = Math.Min( world.Surfaces.Length, sector.FirstSurface + sector.SurfaceCount );
			for ( int surfIdx = Math.Max( 0, sector.FirstSurface ); surfIdx < end; surfIdx++ )
			{
				var surf = world.Surfaces[surfIdx];
				if ( surf is null )
					continue;

				foreach ( int vi in surf.VertexIndices )
				{
					if ( (uint)vi >= (uint)world.Vertices.Length )
						continue;

					bounds = bounds.AddPoint( SithMount.ToSboxPoint( world.Vertices[vi], scale ) );
					any = true;
				}
			}

			if ( any )
			{
				zones.Add( new SectorAudioZone
				{
					Bounds = bounds,
					SoundUrl = sndUrl,
					Volume = sector.AmbientVolume > 0f ? sector.AmbientVolume : 0.5f
				} );
			}
		}

		if ( zones.Count > 0 )
		{
			var ambGo = new GameObject( true, "SectorAmbient" ) { Parent = root };
			ambGo.AddComponent<SithSectorAmbient>().Zones = zones;
		}
	}
}
