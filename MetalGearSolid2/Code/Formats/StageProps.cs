using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Mgs2Tanker.Formats;

using System.Numerics; // inside the namespace so it beats s&box's global Vector3

/// <summary>A model the stage script puts in the level: MGS2 space, rotation in 4096ths of a turn, scale 1 = 100%.</summary>
/// <param name="DoorKind">How it opens, if it is a door you go through (hinged, sliding or the galley's; not a locker or a tray).</param>
public sealed record PropPlacement( string CmdlPath, Vector3 Position, Vector3 Rotation, Vector3 Scale, DoorKind DoorKind = DoorKind.None )
{
	public bool Door => DoorKind != DoorKind.None;
}

/// <summary>
/// Automatic panels retract sideways. The galley has hinged leaves.
/// </summary>
public enum DoorKind { None, Swing, Slide }

/// <summary>Which models a stage's script places, and where. Read-only; unreadable data is reported and skipped.</summary>
/// <summary>A soldier at his start (MGS2 space, feet), his facing there (4096 a turn) and the patrol route he walks, if any.</summary>
public sealed record SoldierSpawn( Vector3 Feet, float Yaw, HzxRoute? Patrol, int Hearing = 4000 );

public static class StageProps
{
	static readonly string[] Locales = { "us", "eu" };

	/// <summary>The stage script, or null when the install has none.</summary>
	public static byte[]? ScriptBytes( IFileSource fs, string stageId )
	{
		foreach ( var loc in Locales )
		{
			var p = $"assets/gcx/{loc}/_bp/scenerio_stage_{stageId}.gcx";
			if ( fs.FileExists( p ) ) return fs.ReadAllBytes( p );
		}
		return null;
	}

	/// <summary>24-bit model hash → model name, from the stage's bp_assets.txt lines for assets/kms models.</summary>
	public static Dictionary<uint, string> ModelNames( IFileSource fs, string stageId )
	{
		var names = new Dictionary<uint, string>();
		foreach ( var loc in Locales )
		{
			var bp = $"{loc}/stage/{stageId}/bp_assets.txt";
			if ( !fs.FileExists( bp ) ) continue;
			foreach ( var line in Encoding.UTF8.GetString( fs.ReadAllBytes( bp ) ).Split( '\n' ) )
			{
				// "assets/kms/us/<name>.cmdl,<stage cache path>,<locale>/stage/<id>/cache/<hash8>.cmdl"
				var parts = line.Trim().Split( ',' );
				if ( parts.Length != 3 || !parts[0].StartsWith( "assets/kms/", StringComparison.Ordinal ) || !parts[0].EndsWith( ".cmdl", StringComparison.Ordinal ) ) continue;
				var file = parts[2][(parts[2].LastIndexOf( '/' ) + 1)..];
				if ( file.Length < 8 || !uint.TryParse( file[..8], System.Globalization.NumberStyles.HexNumber, null, out var hash ) ) continue;
				names.TryAdd( hash, parts[0][(parts[0].LastIndexOf( '/' ) + 1)..^5] );
			}
		}
		return names;
	}

	public static IReadOnlyList<PropPlacement> For( IFileSource fs, string stageId, Action<string>? warn = null )
	{
		byte[]? script;
		Dictionary<uint, string> names;
		try { script = ScriptBytes( fs, stageId ); names = ModelNames( fs, stageId ); }
		catch ( Exception e ) { warn?.Invoke( $"Stage {stageId}: no props: {e.Message}" ); return Array.Empty<PropPlacement>(); }
		if ( script is null ) return Array.Empty<PropPlacement>();

		var core = new HashSet<string>( LevelPieces.For( fs, stageId ), StringComparer.OrdinalIgnoreCase );
		var seen = new HashSet<PropPlacement>();
		var result = new List<PropPlacement>();
		foreach ( var cmd in GcxReader.ReadCommands( script ) )
		{
			// Models pair with positions in equal groups (10 crates, 10 positions; a book and its cover per position).
			int groups = Math.Max( 1, cmd.Positions.Length );
			if ( cmd.Models.Length % groups != 0 ) groups = 1;
			int per = cmd.Models.Length / groups;
			for ( int g = 0; g < groups; g++ )
			{
				var at = cmd.Positions.Length > g ? cmd.Positions[g] : cmd.Positions.FirstOrDefault();
				var rot = cmd.Rotations.Length > g ? cmd.Rotations[g] : cmd.Rotations.FirstOrDefault();
				var scale = cmd.Scales.Length > g ? cmd.Scales[g] : cmd.Scales.Length > 0 ? cmd.Scales[0] : Vector3.One;
				var kept = new List<string>();
				for ( int k = g * per; k < (g + 1) * per; k++ )
				{
					var hash = cmd.Models[k];
					if ( !names.TryGetValue( hash, out var name ) ) continue;   // characters and items not listed as kms models
					if ( kept.Any( k => IsAlternate( k, name ) ) ) continue;
					kept.Add( name );
					var path = $"{FileIndex.ModelDir}/{name}.cmdl";
					var where = at + cmd.ModelOffsets[k];
					if ( core.Contains( path ) || !fs.FileExists( path ) || Skip( fs, name, path, where ) ) continue;
					var p = new PropPlacement( path, where, rot, scale, DoorKindOf( cmd.Actor, name ) );
					if ( seen.Add( p ) ) result.Add( p );
				}
			}
		}
		return result;
	}

	/// <summary>The hinged door actor kind (cabin and hold doors).</summary>
	public const uint DoorActor = 0x55B942;

	/// <summary>The galley door's actor kind (w01d).</summary>
	public const uint GalleyDoorActor = 0x0B6ED3;

	/// <summary>The shutters-and-trays actor kind: its sliding watertight doors are the "sdr" models.</summary>
	public const uint ShutterActor = 0xEBEC24;

	/// <summary>
	/// Whether a model a command places is a door you go through: anything the door actors make, and the sliding
	/// doors ("…sdr…": body and handle) among the shutters and trays. Lockers have their own actor and stay shut.
	/// </summary>
	public static bool IsDoor( uint actor, string model ) => DoorKindOf( actor, model ) != DoorKind.None;

	/// <summary>How a model a command places opens (see <see cref="IsDoor"/>).</summary>
	public static DoorKind DoorKindOf( uint actor, string model ) =>
		actor == GalleyDoorActor ? DoorKind.Swing : actor == DoorActor
		|| actor == ShutterActor && model.Contains( "sdr", StringComparison.OrdinalIgnoreCase ) ? DoorKind.Slide : DoorKind.None;

	/// <summary>Whether a door model is a handle ("…handle…", "…_hnd"), which moves with the door it sits on.</summary>
	public static bool IsDoorHandle( string model ) =>
		model.Contains( "handle", StringComparison.OrdinalIgnoreCase ) || model.ToLowerInvariant().Split( '_' ).Contains( "hnd" );

	/// <summary>The item box actor kind: -p where it sits, -k the box model, -s its shadow card, -i which item.</summary>
	public const uint ItemActor = 0x9AFF54;

	/// <summary>
	/// The item boxes a stage places (rations, ammo): each box model and its shadow card at the command's -p.
	/// Boxes whose -p reads variables instead are left out: those are dropped by soldiers while playing, at
	/// places only known then.
	/// </summary>
	public static IReadOnlyList<PropPlacement> Items( IFileSource fs, string stageId, Action<string>? warn = null )
	{
		byte[]? script;
		Dictionary<uint, string> names;
		try { script = ScriptBytes( fs, stageId ); names = ModelNames( fs, stageId ); }
		catch ( Exception e ) { warn?.Invoke( $"Stage {stageId}: no items: {e.Message}" ); return Array.Empty<PropPlacement>(); }
		if ( script is null ) return Array.Empty<PropPlacement>();
		var result = new List<PropPlacement>();
		foreach ( var cmd in GcxReader.ReadAll( script ) )
		{
			if ( cmd.Actor != ItemActor || cmd.Positions.Length == 0 ) continue;
			var shadows = cmd.Hashes.TryGetValue( 's', out var s ) ? s : Array.Empty<uint>();
			foreach ( var hash in cmd.Models.Concat( shadows ) )
			{
				if ( !names.TryGetValue( hash, out var name ) ) continue;
				var path = $"{FileIndex.ModelDir}/{name}.cmdl";
				if ( !fs.FileExists( path ) ) continue;
				var p = new PropPlacement( path, cmd.Positions[0], Vector3.Zero, Vector3.One );
				if ( !result.Contains( p ) ) result.Add( p );   // the scripts list most boxes twice
			}
		}
		return result;
	}

	/// <summary>The soldier actor kind: start point and patrol route (-d x, y, z, route), route number (-r), hearing (-h).</summary>
	public const uint SoldierActor = 0xF7F777;

	/// <summary>The soldier model: body with head and hands, posed by its skeleton (hips 1125 mm above the soles).</summary>
	public const string SoldierModel = "assets/kms/us/_win/gbs_def.cmdl";

	/// <summary>
	/// Where the stage's soldiers start (mm, MGS2 space, at their feet), one per distinct start point: a soldier with
	/// several routes (difficulty, alert) has one command per route from the same start.
	/// </summary>
	public static IReadOnlyList<Vector3> Soldiers( IFileSource fs, string stageId, Action<string>? warn = null )
	{
		byte[]? script;
		try { script = ScriptBytes( fs, stageId ); }
		catch ( Exception e ) { warn?.Invoke( $"Stage {stageId}: no soldiers: {e.Message}" ); return Array.Empty<Vector3>(); }
		if ( script is null ) return Array.Empty<Vector3>();
		return GcxReader.ReadAll( script ).Where( c => c.Actor == SoldierActor ).SelectMany( c => c.Starts ).Distinct().ToList();
	}

	/// <summary>Each soldier start with the patrol route (-r) of the first command that starts there, if any.</summary>
	public static IReadOnlyDictionary<Vector3, int> SoldierRoutes( IFileSource fs, string stageId )
	{
		var result = new Dictionary<Vector3, int>();
		byte[]? script;
		try { script = ScriptBytes( fs, stageId ); } catch ( Exception ) { return result; }
		if ( script is null ) return result;
		foreach ( var c in GcxReader.ReadAll( script ) )
			if ( c.Actor == SoldierActor && c.Route is { } r )
				foreach ( var s in c.Starts ) result.TryAdd( s, r );
		return result;
	}

	/// <summary>
	/// Places the game lets people stand on a stage (MGS2 mm): patrol route points, soldier starts and item boxes.
	/// Used to start a player in a playable room (<see cref="LevelPieces.FindSpawn"/>).
	/// </summary>
	public static IReadOnlyList<Vector3> WalkablePoints( IFileSource fs, string stageId )
	{
		var points = new List<Vector3>();
		points.AddRange( Routes( fs, stageId ).SelectMany( r => r.Points ).Select( p => p.Position ) );
		points.AddRange( Soldiers( fs, stageId ) );
		points.AddRange( Items( fs, stageId ).Select( i => i.Position ) );
		// Patrol files include the adjoining stairwells. The lower flights are black
		// transition geometry when loaded without the neighbouring deck.
		float deck = stageId switch { "w01c" => 6000, "w01d" => 9000, _ => float.NaN };
		if ( !float.IsNaN( deck ) )
		{
			var main = points.Where( p => MathF.Abs( p.Y - deck ) < 100 ).Distinct().ToList();
			if ( main.Count > 0 ) return main;
		}
		return points.Distinct().ToList();
	}

	/// <summary>The stage's patrol routes, from its navigation file; empty when it has none or can't be read.</summary>
	public static IReadOnlyList<HzxRoute> Routes( IFileSource fs, string stageId, Action<string>? warn = null )
	{
		var path = $"{FileIndex.LevelDir}/{stageId}.hzx";
		try { return fs.FileExists( path ) ? HzxReader.ReadRoutes( fs.ReadAllBytes( path ) ) : Array.Empty<HzxRoute>(); }
		catch ( Exception e ) { warn?.Invoke( $"Stage {stageId}: no routes: {e.Message}" ); return Array.Empty<HzxRoute>(); }
	}

	/// <summary>
	/// The way a soldier at <paramref name="feet"/> faces on <paramref name="route"/> (yaw, 4096 a turn, 0 = +z): at a
	/// point where he waits, its stored facing; at a point he walks through, towards the next place (points under
	/// 10 cm apart are turns on the spot; the last point leads back to the first); more than 1 m from the route,
	/// towards its nearest point, where he heads first. A route with no points gives 0.
	/// </summary>
	public static float RouteYaw( HzxRoute route, Vector3 feet )
	{
		var pts = route.Points;
		if ( pts.Count == 0 ) return 0;
		int k = 0;
		for ( int i = 1; i < pts.Count; i++ )
			if ( Vector3.Distance( pts[i].Position, feet ) < Vector3.Distance( pts[k].Position, feet ) ) k = i;
		var here = pts[k];
		if ( Vector3.Distance( here.Position, feet ) > 1000 ) return YawTo( feet, here.Position );
		if ( here.Wait > 0 ) return here.Facing;
		for ( int j = 1; j < pts.Count; j++ )
		{
			var next = pts[( k + j ) % pts.Count].Position;
			var flat = next - here.Position; flat.Y = 0;
			if ( flat.Length() >= 100 ) return YawTo( here.Position, next );
		}
		return here.Facing;
	}

	/// <summary>How near (mm) a soldier must start to his route for it to set his facing. Many start metres away and
	/// walk there; past this the route number may not mean what the mount thinks (docs/formats/hzx.md).</summary>
	public const float RouteReach = 3000;

	/// <summary>A soldier's facing: from <paramref name="route"/> (<see cref="RouteYaw"/>) when he starts within
	/// <see cref="RouteReach"/> of it, else his widest clear view through <paramref name="world"/> (0 without one).</summary>
	public static float SoldierYaw( HzxRoute? route, Vector3 feet, CmdlMesh? world )
	{
		if ( route is { Points.Count: > 0 } && route.Points.Min( p => Vector3.Distance( p.Position, feet ) ) <= RouteReach ) return RouteYaw( route, feet );
		return world is null ? 0 : FacingYaw( world, feet );
	}

	static float YawTo( Vector3 from, Vector3 to )
	{
		float yaw = MathF.Atan2( to.X - from.X, to.Z - from.Z ) * 4096f / MathF.Tau;
		return yaw < 0 ? yaw + 4096 : yaw;
	}

	/// <summary>The soldier's eyes: a separate model on the head bone (<see cref="SoldierHeadBone"/>). Other gear (backpack, holster, sling) is left off: which bone each hangs from isn't in the files.</summary>
	public const string SoldierEyes = "assets/kms/us/_win/gbs_eye0.cmdl";
	public const int SoldierHeadBone = 12;

	/// <summary>
	/// The stage's soldiers that stand on a floor: their start (feet), their facing there (<see cref="SoldierYaw"/>) and,
	/// when their patrol route passes within <see cref="RouteReach"/> of the start, that route.
	/// </summary>
	public static IReadOnlyList<SoldierSpawn> SoldierSpawns( IFileSource fs, string stageId, CmdlMesh? surroundings = null, Action<string>? warn = null )
	{
		var routes = Routes( fs, stageId, warn );
		var routeOf = SoldierRoutes( fs, stageId );
		var hearing = new Dictionary<Vector3, int>();
		if ( ScriptBytes( fs, stageId ) is { } script )
			foreach ( var cmd in GcxReader.ReadAll( script ) )
				if ( cmd.Actor == SoldierActor && cmd.Hearing is >= 0 and <= 50000 )
					foreach ( var start in cmd.Starts ) hearing.TryAdd( start, cmd.Hearing.Value );
		var result = new List<SoldierSpawn>();
		foreach ( var s in Soldiers( fs, stageId, warn ) )
		{
			if ( surroundings is not null && !StandsOn( surroundings, s ) ) { warn?.Invoke( $"Stage {stageId}: no floor under the soldier start {s}; left out" ); continue; }
			var route = routeOf.TryGetValue( s, out var r ) && r >= 0 && r < routes.Count ? routes[r] : null;
			bool near = route is { Points.Count: > 0 } && route.Points.Min( p => Vector3.Distance( p.Position, s ) ) <= RouteReach;
			result.Add( new SoldierSpawn( s, SoldierYaw( route, s, surroundings ), near ? route : null, hearing.GetValueOrDefault( s, 4000 ) ) );
		}
		return result;
	}

	/// <summary>
	/// The stage's soldiers as placements of <see cref="SoldierModel"/>, lifted so their soles touch the start point,
	/// each with <see cref="SoldierEyes"/> at its head bone.
	/// </summary>
	public static IReadOnlyList<PropPlacement> SoldierPlacements( IFileSource fs, string stageId, TextureCatalog catalog, CmdlMesh? surroundings = null, Action<string>? warn = null )
	{
		var starts = Soldiers( fs, stageId, warn );
		if ( starts.Count == 0 || !fs.FileExists( SoldierModel ) ) return Array.Empty<PropPlacement>();
		float lift; Vector3? head = null;
		try
		{
			lift = -ModelLoader.Load( fs, SoldierModel, catalog, warn ).BoundsMin.Y;
			var bones = KmsReader.ReadBones( fs.ReadAllBytes( ModelLoader.KmsPathFor( SoldierModel ) ) );
			if ( bones.Length > SoldierHeadBone && fs.FileExists( SoldierEyes ) )
			{
				var at = Vector3.Zero;
				for ( int b = SoldierHeadBone, n = 0; b >= 0 && b < bones.Length && n < bones.Length; b = bones[b].Parent, n++ ) at += bones[b].Offset;
				head = at;
			}
		}
		catch ( Exception e ) { warn?.Invoke( $"Stage {stageId}: no soldiers: {e.Message}" ); return Array.Empty<PropPlacement>(); }
		var routes = Routes( fs, stageId, warn );
		var routeOf = SoldierRoutes( fs, stageId );
		var result = new List<PropPlacement>();
		foreach ( var s in starts )
		{
			if ( surroundings is not null && !StandsOn( surroundings, s ) ) { warn?.Invoke( $"Stage {stageId}: no floor under the soldier start {s}; left out" ); continue; }
			var hips = s + new Vector3( 0, lift, 0 );
			// The game's own facing from the soldier's patrol route; without one, his widest clear view.
			float yaw = SoldierYaw( routeOf.TryGetValue( s, out var r ) && r >= 0 && r < routes.Count ? routes[r] : null, s, surroundings );
			var turn = new Vector3( 0, yaw, 0 );
			result.Add( new PropPlacement( SoldierModel, hips, turn, Vector3.One ) );
			if ( head is { } h ) result.Add( new PropPlacement( SoldierEyes, hips + Vector3.Transform( h, Units.RotationMgs( turn ) ), turn, Vector3.One ) );
		}
		return result;
	}

	/// <summary>
	/// A facing for someone standing at <paramref name="feet"/> (yaw, 4096 units a turn, 0 = +z): of 16 directions,
	/// the one with the longest clear view at eye height (1.6 m) through <paramref name="world"/>, up to 20 m. Used for
	/// soldiers without a usable patrol route (<see cref="RouteYaw"/>): it turns them into the room rather than at a wall.
	/// </summary>
	public static float FacingYaw( CmdlMesh world, Vector3 feet )
	{
		const int Directions = 16; const float Reach = 20000;
		var eye = feet + new Vector3( 0, 1600, 0 );
		var clear = new float[Directions];
		var p = world.Positions; var idx = world.Indices;
		for ( int d = 0; d < Directions; d++ )
		{
			float a = d * MathF.Tau / Directions;
			var dir = new Vector3( MathF.Sin( a ), 0, MathF.Cos( a ) );
			clear[d] = Reach;
			for ( int t = 0; t + 2 < idx.Length; t += 3 )
				if ( RayHit( eye, dir, p[idx[t]], p[idx[t + 1]], p[idx[t + 2]] ) is { } h && h < clear[d] ) clear[d] = h;
		}
		// the middle of the widest run of directions that see (nearly) as far as the best one
		float best = clear.Max();
		bool Open( int d ) => clear[( d % Directions + Directions ) % Directions] >= best - 1;
		if ( Enumerable.Range( 0, Directions ).All( Open ) ) return 0;
		int bestStart = 0, bestLen = 0;
		for ( int d = 0; d < Directions; d++ )
		{
			if ( !Open( d ) || Open( d - 1 ) ) continue;   // runs start after a closed direction
			int len = 0; while ( Open( d + len ) ) len++;
			if ( len > bestLen ) { bestLen = len; bestStart = d; }
		}
		return ( ( bestStart * 2 + bestLen - 1 ) % ( 2 * Directions ) ) * 4096f / ( 2 * Directions );
	}

	/// <summary>Whether a surface of <paramref name="world"/> lies under <paramref name="feet"/>: from 30 cm below to 10 cm above.</summary>
	public static bool StandsOn( CmdlMesh world, Vector3 feet )
	{
		var p = world.Positions; var idx = world.Indices;
		for ( int t = 0; t + 2 < idx.Length; t += 3 )
			if ( RayHit( feet + new Vector3( 0, 100, 0 ), new Vector3( 0, -1, 0 ), p[idx[t]], p[idx[t + 1]], p[idx[t + 2]], 0 ) is { } h && h <= 400 ) return true;
		return false;
	}

	/// <summary>Distance along the ray to the triangle, either side (Möller–Trumbore), or null.</summary>
	static float? RayHit( Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c, float minT = 1 )
	{
		var e1 = b - a; var e2 = c - a;
		var pv = Vector3.Cross( d, e2 ); float det = Vector3.Dot( e1, pv );
		if ( MathF.Abs( det ) < 1e-6f ) return null;
		float inv = 1 / det; var tv = o - a;
		float u = Vector3.Dot( tv, pv ) * inv; if ( u < 0 || u > 1 ) return null;
		var qv = Vector3.Cross( tv, e1 ); float v = Vector3.Dot( d, qv ) * inv; if ( v < 0 || u + v > 1 ) return null;
		float t = Vector3.Dot( e2, qv ) * inv;
		return t >= minT ? t : null;
	}

	/// <summary>
	/// Where the script puts each core level piece (see <see cref="LevelPieces.For"/>): every offset it gives the
	/// piece, deduplicated. Pieces the script doesn't name, or names without an offset, are absent or at zero.
	/// </summary>
	public static Dictionary<string, List<Vector3>> LevelPlacements( IFileSource fs, string stageId )
	{
		var result = new Dictionary<string, List<Vector3>>( StringComparer.OrdinalIgnoreCase );
		byte[]? script; Dictionary<uint, string> names;
		try { script = ScriptBytes( fs, stageId ); names = ModelNames( fs, stageId ); }
		catch ( Exception ) { return result; }
		if ( script is null ) return result;
		var core = new HashSet<string>( LevelPieces.For( fs, stageId ), StringComparer.OrdinalIgnoreCase );
		foreach ( var cmd in GcxReader.ReadCommands( script ) )
			for ( int k = 0; k < cmd.Models.Length; k++ )
			{
				if ( !names.TryGetValue( cmd.Models[k], out var name ) ) continue;
				var path = $"{FileIndex.ModelDir}/{name}.cmdl";
				if ( !core.Contains( path ) ) continue;
				var at = cmd.Positions.FirstOrDefault() + cmd.ModelOffsets[k];
				if ( !result.TryGetValue( path, out var list ) ) result[path] = list = new();
				if ( !list.Contains( at ) ) list.Add( at );
			}
		return result;
	}

	/// <summary>Some floors are placed by the script, separate from the architecture.</summary>
	public static CmdlMesh SpawnFloors( IFileSource fs, CmdlMesh level, IEnumerable<PropPlacement> props, TextureCatalog catalog )
	{
		var floors = props.Where( p => p.CmdlPath.EndsWith( "/w01af.cmdl", StringComparison.OrdinalIgnoreCase )
			|| p.CmdlPath.EndsWith( "_floor.cmdl", StringComparison.OrdinalIgnoreCase ) ).ToArray();
		return floors.Length == 0 ? level : LevelPieces.Combine( new[] { level, WorldMesh( fs, floors, catalog ) } );
	}

	/// <summary>
	/// The placed props as one mesh in MGS2 world space: each vertex moved by its .kms origin, scaled, rotated and
	/// moved to the placement. Unreadable models are reported and skipped.
	/// </summary>
	public static CmdlMesh WorldMesh( IFileSource fs, IEnumerable<PropPlacement> props, TextureCatalog catalog, Action<string>? warn = null )
	{
		var parts = new List<CmdlMesh>();
		foreach ( var p in props )
		{
			try
			{
				var m = ModelLoader.Load( fs, p.CmdlPath, catalog, warn );
				var origin = ModelLoader.Origin( fs, p.CmdlPath, warn );
				var q = Units.RotationMgs( p.Rotation );
				var pos = m.Positions.Select( v => p.Position + Vector3.Transform( (v + origin) * p.Scale, q ) ).ToArray();
				Vector3 min = new( float.MaxValue ), max = new( float.MinValue );
				foreach ( var v in pos ) { min = Vector3.Min( min, v ); max = Vector3.Max( max, v ); }
				if ( pos.Length == 0 ) min = max = Vector3.Zero;
				parts.Add( m with { Positions = pos, BoundsMin = min, BoundsMax = max } );
			}
			catch ( Exception e ) { warn?.Invoke( $"Skipping {p.CmdlPath}: {e.Message}" ); }
		}
		return LevelPieces.Combine( parts );
	}

	/// <summary>
	/// Models a map leaves out: characters ("_def": Olga, crew), sky cards ("_sky", drawn around the camera in-game),
	/// item pickups ("_ibox"), broken states (<see cref="IsBroken"/>), helpers with no texture at all (shadow or
	/// collision volumes such as w00k2), and small local models whose command gave no position this reader decodes
	/// (they would all pile up at the origin).
	/// </summary>
	static bool Skip( IFileSource fs, string name, string cmdlPath, Vector3 at )
	{
		if ( name.Contains( "_def", StringComparison.Ordinal ) || name.EndsWith( "_sky", StringComparison.Ordinal ) || name.Contains( "_sky_", StringComparison.Ordinal ) ) return true;
		if ( name.Contains( "_ibox", StringComparison.Ordinal ) || IsBroken( name ) ) return true;
		var kms = ModelLoader.KmsPathFor( cmdlPath );
		if ( !fs.FileExists( kms ) ) return false;
		try
		{
			var data = fs.ReadAllBytes( kms );
			if ( KmsReader.ReadTextureHashes( data ).All( h => h is 0 or KmsReader.EmptyObject ) ) return true;
			if ( at != Vector3.Zero ) return false;
			// Built around its own origin (a lamp, a dish), not in place in the stage: it needs a position. Small only,
			// so room-sized pieces that happen to straddle the stage origin (w01b2a) stay.
			var origin = KmsReader.ReadOrigin( data );
			var (min, max) = KmsReader.ReadBounds( data );
			min += origin; max += origin;
			return min.X <= 0 && max.X >= 0 && min.Z <= 0 && max.Z >= 0 && Vector3.Distance( min, max ) < 3000;
		}
		catch ( FormatException ) { return false; }
	}

	/// <summary>Broken states the game swaps in when a prop is shot: "…brk", "…bro", "…bros", "…brol" (e.g. gls_01brk, tomato_bros_cm, dishbrol_cm).</summary>
	static string StripStage( string n ) { int s = n.IndexOf( "_stage_", StringComparison.Ordinal ); return s > 0 ? n[..s] : n; }

	public static bool IsBroken( string name ) =>
		Regex.IsMatch( StripStage( name ), @"brk|bro[sl]?(_|$)", RegexOptions.CultureInvariant );

	/// <summary>
	/// The height most placed props stand at: the stage's gameplay floor. Placements at the origin (world-space parts)
	/// don't count. Null when there are none.
	/// </summary>
	public static float? FloorHeight( IEnumerable<PropPlacement> props )
	{
		var ys = props.Where( p => p.Position != Vector3.Zero ).GroupBy( p => p.Position.Y ).OrderByDescending( g => g.Count() ).ThenBy( g => g.Key ).ToList();
		return ys.Count == 0 ? null : ys[0].Key;
	}

	/// <summary>
	/// Whether <paramref name="other"/> is another state of <paramref name="first"/> that the game swaps in (broken
	/// "_brk"/"_bro", or lit/unlit "…a"/"…b"), so only the first is drawn. Separate parts such as a lamp head "…x" are not.
	/// </summary>
	public static bool IsAlternate( string first, string other )
	{
		static string Base( string n ) { int s = n.IndexOf( "_stage_", StringComparison.Ordinal ); return s > 0 ? n[..s] : n; }
		var a = Base( first ); var b = Base( other );
		if ( b.StartsWith( a + "_brk", StringComparison.Ordinal ) || b.StartsWith( a + "_bro", StringComparison.Ordinal ) ) return true;
		return a.Length == b.Length && a.Length > 1 && a[..^1] == b[..^1] && char.IsLetter( a[^1] ) && char.IsLetter( b[^1] );
	}
}
