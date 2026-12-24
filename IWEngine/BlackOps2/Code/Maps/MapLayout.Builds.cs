using BlackOps2.Formats;

namespace BlackOps2;

// What can be built on a map
sealed partial class MapLayout
{
	public BuildPlan[] Builds { get; private init; } = [];

	/// <summary>Only when all of a map is played on.</summary>
	static bool CanBuild( MapKind kind ) => kind.Mode.StartsWith( "zclassic" );

	static BuildPlan[] FindBuilds( MapKind kind, ZoneAssets assets, ILookup<string, Dictionary<string, string>> named, (string Id, Transform At)[] machines )
	{
		Dictionary<string, string>[] Things( string name ) => named[name].Where( x => IsThere( kind, x ) ).ToArray();
		var tables = Things( BuildKind.AnyBench ).Select( ( x, i ) => new BenchPlan( $"table{i}", Things( Get( x, "target" ) ).Select( Place ).FirstOrDefault( Place( x ) ), Point( x ) ) ).ToArray();
		var plans = new List<BuildPlan>();
		foreach ( var build in BuildKind.All )
		{
			if ( build.Device == Device.Shield && build.Model is { } shield && !assets.Models.ContainsKey( shield ) ) continue;
			var benches = build.Trigger is null ? tables : Things( build.Trigger ).Select( x => new BenchPlan( build.Id, Things( Get( x, "target" ) ).Where( y => y.ContainsKey( "model" ) ).Select( Place ).FirstOrDefault( new Transform( Point( x ), Turn( Get( x, "script_angles" ) is { Length: > 0 } way ? way : "0 0 0" ) ) ), Point( x ) ) ).Take( 1 ).ToArray();
			if ( benches.Length == 0 ) continue;
			(string, Transform)? machine = null;
			if ( build.Machine is { } wanted )
			{
				if ( machines.FirstOrDefault( x => x.Id == wanted ) is not { Id: not null } found ) continue;
				machine = found;
				benches = [benches[0] with { At = found.At }];
			}
			var parts = build.Parts.Select( x =>
			{
				var places = Things( x.Name ).Where( y => Get( y, "classname" ) != "script_model" && y.ContainsKey( "origin" ) ).ToArray();
				var model = x.Model ?? places.Select( y => Get( y, "model" ) ).FirstOrDefault( y => y.Length > 0 );
				Transform? built = x.Socket is null ? Things( x.Name ).Where( y => Get( y, "classname" ) == "script_model" ).Select( y => (Transform?)Place( y ) ).FirstOrDefault() : null;
				return new BuildPart( x.Name.StartsWith( "equip_" ) || x.Model is null ? x.Name[(x.Name.LastIndexOf( '_' ) + 1)..] : x.Model, model, x.Socket, x.Icon, places.Select( Place ).ToArray(), built );
			} ).ToArray();
			// Some maps only have what was left of others
			if ( parts.Any( x => x.Model is null || x.Spots.Length == 0 || x.Socket is null && x.Built is null ) ) continue;
			plans.Add( new( build.Id, build.Title, build.Model, parts, benches ) { Gun = build.Gun, Device = build.Device, Machine = machine, IsShared = build.IsShared } );
		}
		// It flies once, and needs fuel for every time after that
		if ( plans.FirstOrDefault( x => x.Id == BuildKind.Plane ) is { } plane )
		{
			var cans = Enumerable.Range( 1, 5 ).SelectMany( x => Things( BuildKind.FuelName + x ).Take( 1 ) ).Select( ( x, i ) => new BuildPart( $"can {i + 1}", BuildKind.FuelModel, null, "zom_hud_craftable_plane_gascan", [Place( x )], null ) ).ToArray();
			if ( cans.Length > 0 ) plans.Add( new( BuildKind.Fuel, "Fuel", null, cans, plane.Benches ) { IsShared = true } );
		}
		return plans.ToArray();
	}
}
