using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Source1;

partial class RespawnMapLoader
{
	private const int MaxUnsimplifiedHullVertices = 44;

	private readonly List<PhysicsGroupDescription> _worldPhysics = [];
	private readonly Dictionary<int, List<InlineCollision>> _inlineCollision = [];
	private IReadOnlyDictionary<int, IReadOnlyDictionary<uint, RespawnWorldCollision.Group>> _pendingInlineCollision;
	private Func<int, Surface> _inlineSurfaceResolver;

	private sealed record InlineCollision( uint Contents, PhysicsGroupDescription Physics, Surface FluidSurface, bool IsSlime );

	[Flags]
	private enum Channels { None = 0, Player = 1, Npc = 2, Physics = 4, Bullet = 8 }

	private const Channels AllChannels = Channels.Player | Channels.Npc | Channels.Physics | Channels.Bullet;
	private const string TitanClip = "r2_titanclip";
	private const uint ActorSolid = BspContents.Solid | BspContents.Window | BspContents.Grate | BspContents.Moveable | BspContents.Monster;
	private const uint ShotSolid = BspContents.Solid | BspContents.Window | BspContents.Moveable | BspContents.BulletClip | BspContents.Monster | BspContents.Debris | BspContents.Hitbox;

	private static Channels CollisionChannels( uint contents )
	{
		var channels = Channels.None;
		if ( (contents & (ActorSolid | BspContents.PlayerClip)) != 0 ) channels |= Channels.Player;
		if ( (contents & (ActorSolid | BspContents.NpcClip)) != 0 ) channels |= Channels.Npc;
		if ( (contents & (ActorSolid | BspContents.PhysicsClip)) != 0 ) channels |= Channels.Physics;
		if ( (contents & ShotSolid) != 0 ) channels |= Channels.Bullet;
		return channels;
	}

	private static bool IsClip( Channels channels ) => channels != Channels.None && channels != AllChannels;

	// Source bullet traces skip playerclip. Keep masks that include bullets distinct.
	private static string ClipTag( Channels channels ) => channels switch
	{
		Channels.Player or (Channels.Player | Channels.Npc) => "playerclip",
		Channels.Npc => "source1_npcclip",
		_ => $"source1_clip_{(int)channels:x}",
	};

	// Non-solid, non-titanclip, non-fluid CM groups (e.g. BlockLos foliage sight volumes: 13,930 hulls on mp_homestead)
	// participate in no engine collision or fluid queries and add multi-millisecond Physics.NativeStep broadphase cost.
	private static bool HasActiveCollisionGroup( uint contents ) =>
		CollisionChannels( contents ) != Channels.None
		|| (contents & (BspContents.TitanClip | BspContents.FluidMask)) != 0;

	private static bool HasUsableInlineCollision( IReadOnlyDictionary<int, IReadOnlyDictionary<uint, RespawnWorldCollision.Group>> inlineCollision, int modelIndex )
	{
		if ( inlineCollision is null || !inlineCollision.TryGetValue( modelIndex, out var groups ) )
			return false;
		foreach ( var (contents, group) in groups )
		{
			if ( contents != 0 && HasActiveCollisionGroup( contents ) && (group.BrushHulls.Count > 0 || group.TricollTriangles.Count > 0) )
				return true;
		}
		return false;
	}

	private void BuildWorldCollision( RespawnBsp bsp, GameObject world, RespawnWorldCollision.Map collision )
	{
		var textureNames = bsp.TextureNames();
		var surfaceCache = new Dictionary<int, Surface>();
		Surface ResolveTexDataSurface( int texData )
		{
			if ( surfaceCache.TryGetValue( texData, out var cached ) ) return cached;
			var name = texData >= 0 && texData < textureNames.Length ? textureNames[texData] : null;
			var surfaceProp = name is null ? null : ResolveSurfaceProp( name );
			return surfaceCache[texData] = Host.GetSurface( surfaceProp ?? "default", path );
		}

		foreach ( var (contents, group) in collision.World )
		{
			if ( contents == 0 || !HasActiveCollisionGroup( contents ) ) continue;
			if ( group.BrushHulls.Count == 0 && group.TricollTriangles.Count == 0 ) continue;
			var resourceName = $"source1/{Host.Ident}/{path}/world_cm_{contents:x8}.vphys";
			_worldPhysics.Add( AddWorldCollisionGroup( world, resourceName, contents, group, ResolveTexDataSurface ) );
		}

		// Cook inline CM lazily when BuildEntities attaches a real solid brush, skipping fog_volume/trigger/disabled brushes.
		_pendingInlineCollision = collision.Inline;
		_inlineSurfaceResolver = ResolveTexDataSurface;
	}

	private void ClearPendingInlineCollision()
	{
		_pendingInlineCollision = null;
		_inlineSurfaceResolver = null;
	}

	private bool HasInlineCollision( int modelIndex ) =>
		_inlineCollision.ContainsKey( modelIndex ) || HasUsableInlineCollision( _pendingInlineCollision, modelIndex );

	private List<InlineCollision> GetOrBuildInlineCollision( int modelIndex )
	{
		if ( _inlineCollision.TryGetValue( modelIndex, out var cached ) ) return cached;
		if ( _pendingInlineCollision is null || _inlineSurfaceResolver is null
			|| !_pendingInlineCollision.TryGetValue( modelIndex, out var groups ) )
			return null;

		var entries = new List<InlineCollision>();
		foreach ( var (contents, group) in groups )
		{
			if ( contents == 0 || !HasActiveCollisionGroup( contents ) ) continue;
			if ( group.BrushHulls.Count == 0 && group.TricollTriangles.Count == 0 ) continue;
			var resourceName = $"source1/{Host.Ident}/{path}/brush_{modelIndex}_cm_{contents:x8}.vphys";
			var built = CreateCollisionPhysics( resourceName, contents, group, _inlineSurfaceResolver );
			_worldPhysics.Add( built.Physics );
			entries.Add( new InlineCollision( contents, built.Physics, built.FluidSurface, built.IsSlime ) );
		}
		if ( entries.Count == 0 ) return null;
		_inlineCollision[modelIndex] = entries;
		return entries;
	}

	/// <summary>Native CM for an inline model, one transformed child collider per original contents value.</summary>
	private void AttachInlineCollision( GameObject owner, int modelIndex, bool isStatic )
	{
		if ( GetOrBuildInlineCollision( modelIndex ) is not { } entries ) return;
		foreach ( var entry in entries )
		{
			var child = new GameObject( false, $"r2_inline_contents_{entry.Contents:x8}" )
			{
				Parent = owner,
				IsStatic = isStatic
			};
			var collider = child.AddComponent<PhysicsCollider>();
			collider.Static = isStatic;
			collider.Physics = entry.Physics;
			ClassifyCollision( child, collider, entry.Contents, CollisionChannels( entry.Contents ), entry.FluidSurface, entry.IsSlime, isWorld: false );
			child.Enabled = true;
		}
	}

	private string ResolveSurfaceProp( string materialName )
	{
		if ( Mount.Assets?.GetMaterialSurfaceProp( materialName ) is { Length: > 0 } rpakProp )
			return rpakProp;

		var vmtPath = VmtFile.NormalizePath( materialName, ".vmt" );
		if ( Host.GetContentPath( vmtPath, "" ) is null )
			return null;

		try
		{
			var vmt = VmtFile.Load( vmtPath, p => Host.OpenContentFile( p ), null,
				diagnostic => Log.Trace( $"{diagnostic.Path}:{diagnostic.Line}: {diagnostic.Message}" ) );
			var parameters = new VmtParameters( vmt.Parameters, vmtPath );
			var prop = parameters.String( "$surfaceprop" );
			return string.IsNullOrWhiteSpace( prop ) ? null : prop;
		}
		catch ( Exception e ) when ( e is FileNotFoundException or InvalidDataException or NotSupportedException )
		{
			Log.Trace( $"{path}: surface properties could not be read from '{vmtPath}': {e.Message}" );
			return null;
		}
	}

	private (PhysicsGroupDescription Physics, Surface FluidSurface, bool IsSlime) CreateCollisionPhysics( string resourceName, uint contents,
		RespawnWorldCollision.Group group, Func<int, Surface> resolveSurface )
	{
		var channels = CollisionChannels( contents );
		var isTitanClip = (contents & BspContents.TitanClip) != 0;
		var isSolid = channels != Channels.None || isTitanClip;
		var isFluid = !isSolid && (contents & BspContents.FluidMask) != 0;
		var isSlime = (contents & BspContents.Slime) != 0;

		PhysicsGroupDescription physics;
		Surface fluidSurface = null;
		if ( !isSolid )
		{
			// Trigger-only groups (fluids and non-blocking volumes) need neither Mass nor per-face surface lookup.
			var triggerSurface = isFluid ? (fluidSurface = Host.GetSurface( isSlime ? "slime" : "water", path )) : Host.GetSurface( "default", path );
			var body = new PhysicsBodyBuilder { Surface = triggerSurface };
			foreach ( var hull in group.BrushHulls ) AddBrushHull( body, hull.Vertices );
			if ( group.TricollTriangles.Count > 0 )
				AddTricollMesh( body, group.TricollTriangles, new byte[group.TricollTexData.Count] );
			physics = PhysicsGroupDescription.Create( resourceName, [body], [triggerSurface] );
		}
		else
		{
			var bodies = new Dictionary<Surface, PhysicsBodyBuilder>();
			var surfaces = new List<Surface>();
			var surfaceIndices = new Dictionary<Surface, byte>();

			byte GetMaterial( Surface surface )
			{
				if ( surfaceIndices.TryGetValue( surface, out var index ) )
					return index;
				if ( surfaces.Count >= 256 )
					throw new NotSupportedException( $"{path}: collision exceeds the native 256-surface material table." );
				index = (byte)surfaces.Count;
				surfaceIndices.Add( surface, index );
				surfaces.Add( surface );
				return index;
			}

			PhysicsBodyBuilder GetBody( Surface surface )
			{
				if ( !bodies.TryGetValue( surface, out var body ) )
				{
					body = new PhysicsBodyBuilder { Mass = 1000, Surface = surface };
					bodies.Add( surface, body );
					GetMaterial( surface );
				}
				return body;
			}

			foreach ( var hull in group.BrushHulls )
				AddBrushHull( GetBody( resolveSurface( hull.TexData ) ), hull.Vertices );

			if ( group.TricollTriangles.Count > 0 )
			{
				var materials = new byte[group.TricollTexData.Count];
				for ( var i = 0; i < materials.Length; i++ )
					materials[i] = GetMaterial( resolveSurface( group.TricollTexData[i] ) );
				AddTricollMesh( GetBody( surfaces[materials[0]] ), group.TricollTriangles, materials );
			}

			physics = PhysicsGroupDescription.Create( resourceName, [.. bodies.Values], surfaces );
		}
		return (physics, fluidSurface, isSlime);
	}

	private PhysicsGroupDescription AddWorldCollisionGroup( GameObject world, string resourceName, uint contents,
		RespawnWorldCollision.Group group, Func<int, Surface> resolveSurface )
	{
		var built = CreateCollisionPhysics( resourceName, contents, group, resolveSurface );
		var tag = $"r2_contents_{contents:x8}";
		var child = new GameObject( false, tag ) { Parent = world, IsStatic = true };
		child.Tags.Add( tag );
		var collider = child.AddComponent<PhysicsCollider>();
		collider.Static = true;
		collider.Physics = built.Physics;
		ClassifyCollision( child, collider, contents, CollisionChannels( contents ), built.FluidSurface, built.IsSlime );
		child.Enabled = true;
		return built.Physics;
	}

	private static void AddBrushHull( PhysicsBodyBuilder body, Vector3[] vertices )
	{
		// A triangulated convex has at most 6V-12 half-edges; native hulls allow 256.
		// IVR retains authored points instead of expanding the hull or dropping it.
		PhysicsBodyBuilder.HullSimplify? simplify = vertices.Length > MaxUnsimplifiedHullVertices
			? new PhysicsBodyBuilder.HullSimplify { Method = PhysicsBodyBuilder.SimplifyMethod.IVR }
			: null;
		body.AddHull( vertices, simplify: simplify );
	}

	private static void AddTricollMesh( PhysicsBodyBuilder body, List<Vector3> triangles, byte[] materials )
	{
		var vertices = new List<Vector3>();
		var vertexIndices = new Dictionary<Vector3, uint>();
		var indices = new uint[triangles.Count];
		for ( var i = 0; i < triangles.Count; i++ )
		{
			var point = triangles[i];
			if ( !vertexIndices.TryGetValue( point, out var index ) )
			{
				index = (uint)vertices.Count;
				vertexIndices.Add( point, index );
				vertices.Add( point );
			}
			indices[i] = index;
		}

		body.AddMesh( CollectionsMarshal.AsSpan( vertices ), indices, materials );
	}

	private static void AddRespawnTags( GameObject child, uint contents )
	{
		if ( (contents & BspContents.NoGrapple) != 0 ) child.Tags.Add( "r2_nograpple" );
		if ( (contents & BspContents.NoClimb) != 0 ) child.Tags.Add( "r2_nowallrun" );
		if ( (contents & BspContents.BlockLos) != 0 ) child.Tags.Add( "r2_blocklos" );
		if ( (contents & BspContents.OperatorClip) != 0 ) child.Tags.Add( "r2_operatorclip" );
	}

	private void ClassifyCollision( GameObject child, PhysicsCollider collider, uint contents,
		Channels channels, Surface fluidSurface, bool isSlime, bool isWorld = true )
	{
		AddRespawnTags( child, contents );
		var isTitanClip = (contents & BspContents.TitanClip) != 0;

		if ( channels == AllChannels )
		{
			if ( isWorld )
				child.Tags.Add( "world" );
			if ( BspFile.IsWindowOnly( (int)contents ) ) child.Tags.Add( "source1_window" );
			return;
		}
		if ( IsClip( channels ) )
		{
			// IgnoreTraces would also hide the clip from the player controller's hull sweeps.
			child.Tags.Add( ClipTag( channels ) );
			child.Tags.Add( "passaudio" );
			// Non-player clips use IsTrigger so they do not exhaust TagExclude[8]; queries opt in via HitTriggers().
			if ( (channels & Channels.Player) == 0 )
				collider.IsTrigger = true;
			return;
		}
		if ( isTitanClip )
		{
			child.Tags.Add( TitanClip );
			child.Tags.Add( "passaudio" );
			collider.IsTrigger = true;
			return;
		}

		collider.IsTrigger = true;
		child.Tags.Add( "trigger" );
		if ( fluidSurface is null ) return;

		collider.Surface = fluidSurface;
		child.Tags.Add( "water" );
		if ( isSlime ) child.Tags.Add( "slime" );
		child.AddComponent<WaterImpact>().Mount = Host.Ident;
	}

	/// <summary>Applies R2 collision channels to a prop collider without turning tags into extra world objects.</summary>
	private static void ClassifyPropCollision( GameObject go, Collider collider, uint contents )
	{
		AddRespawnTags( go, contents );
		var channels = CollisionChannels( contents );
		if ( channels == AllChannels ) return;

		if ( IsClip( channels ) )
			go.Tags.Add( ClipTag( channels ) );
		else if ( (contents & BspContents.TitanClip) != 0 )
			go.Tags.Add( TitanClip );
		else
			go.Tags.Add( "trigger" );
		if ( (channels & Channels.Player) == 0 )
			collider.IsTrigger = true;
	}

	private const float StaticPropCollisionChunkSize = 1024f;
	private string MapPath => path;

	private readonly record struct PropCollisionChunkKey( int CellX, int CellY, uint Contents );

	/// <summary>
	/// Merges non-articulated static prop convex hulls into spatial chunks grouped by clip mask,
	/// avoiding thousands of per-prop ModelCollider GameObjects and PhysicsBody broadphase entries.
	/// </summary>
	private sealed class StaticPropCollisionMerger( RespawnMapLoader loader )
	{
		private sealed class Chunk
		{
			public readonly Dictionary<Surface, PhysicsBodyBuilder> Bodies = [];
			public readonly List<Surface> Surfaces = [];
			public int HullCount;

			public PhysicsBodyBuilder GetBody( Surface surface )
			{
				if ( Bodies.TryGetValue( surface, out var body ) )
					return body;
				if ( Surfaces.Count >= 256 )
					return Bodies[Surfaces[0]];
				body = new PhysicsBodyBuilder { Mass = 1000, Surface = surface };
				Bodies.Add( surface, body );
				Surfaces.Add( surface );
				return body;
			}
		}

		private static int _collisionGeneration;
		private readonly Dictionary<PropCollisionChunkKey, Chunk> _chunks = [];
		private readonly Dictionary<string, Surface> _surfaces = new( StringComparer.OrdinalIgnoreCase );

		private static bool IsFinite( Vector3 v ) => float.IsFinite( v.x ) && float.IsFinite( v.y ) && float.IsFinite( v.z );

		private Surface ResolveSurface( string surfaceProp )
		{
			var key = string.IsNullOrWhiteSpace( surfaceProp ) ? "default" : surfaceProp;
			if ( !_surfaces.TryGetValue( key, out var surface ) )
				_surfaces[key] = surface = loader.Host.GetSurface( key, loader.MapPath );
			return surface;
		}

		public bool Add( PhyFile.Solid solid, Transform transform, uint contents )
		{
			if ( solid.Convexes.Count == 0 || !IsFinite( transform.Position )
				|| !float.IsFinite( transform.Scale.x ) || transform.Scale.x <= 0f )
				return false;

			Chunk chunk = null;
			PhysicsBodyBuilder body = null;
			foreach ( var convex in solid.Convexes )
			{
				if ( convex.Length < 4 )
					continue;
				var worldVertices = new Vector3[convex.Length];
				var finite = true;
				for ( var v = 0; v < convex.Length; v++ )
				{
					var world = transform.PointToWorld( convex[v] );
					if ( !IsFinite( world ) )
					{
						finite = false;
						break;
					}
					worldVertices[v] = world;
				}
				if ( !finite )
					continue;
				if ( chunk is null )
				{
					var key = new PropCollisionChunkKey(
						(int)MathF.Floor( transform.Position.x / StaticPropCollisionChunkSize ),
						(int)MathF.Floor( transform.Position.y / StaticPropCollisionChunkSize ),
						contents );
					if ( !_chunks.TryGetValue( key, out chunk ) )
						_chunks[key] = chunk = new Chunk();
					body = chunk.GetBody( ResolveSurface( solid.SurfaceProperty ) );
				}
				AddBrushHull( body, worldVertices );
				chunk.HullCount++;
			}
			return chunk is not null;
		}

		public void Build( GameObject parent )
		{
			var generation = Interlocked.Increment( ref _collisionGeneration );
			var chunkIndex = 0;
			foreach ( var (key, chunk) in _chunks )
			{
				if ( chunk.HullCount == 0 || chunk.Bodies.Count == 0 )
					continue;
				var resourceName = $"source1/{loader.Host.Ident}/{loader.MapPath}/static_prop_col_{generation}_{chunkIndex++}_{key.Contents:x8}.vphys";
				var physics = PhysicsGroupDescription.Create( resourceName, [.. chunk.Bodies.Values], chunk.Surfaces );
				loader._worldPhysics.Add( physics );

				var go = new GameObject( false, $"prop_col_{key.CellX}_{key.CellY}_{key.Contents:x8}" )
				{
					Parent = parent,
					IsStatic = true
				};
				var collider = go.AddComponent<PhysicsCollider>();
				collider.Static = true;
				collider.Physics = physics;
				ClassifyPropCollision( go, collider, key.Contents );
				go.Enabled = true;
			}
		}
	}
}
