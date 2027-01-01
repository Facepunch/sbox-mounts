namespace IWEngine.CallOfDuty4;

/// <summary>A colour that guns can have.</summary>
/// <param name="Number">Which of the models of a gun has it, or 0 for the usual one.</param>
/// <param name="Missing">What it takes to get it.</param>
sealed record Camo( int Number, string Id, string Title, string About, string Icon, string Missing )
{
	public const string Golden = "camo_gold";

	static string[][] _source;
	static Camo[] _all = [];

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	/// <summary>All of them, by the game's own table.</summary>
	public static Camo[] All
	{
		get
		{
			if ( Mount is not { } mount || mount.TableOf( "mp/attachmenttable.csv" ) is not { } table || table == _source ) return _all;
			_source = table;
			string words( string name ) => mount.TextOf( name )?.Trim() ?? "";
			return _all = table.Where( x => x.Length > 11 && x[2] == "camo" ).Select( x => new Camo( x[11].ToInt(), x[4], words( x[3] ), words( x[7] ), x[6], words( x[8] ) ) ).ToArray();
		}
	}

	public static Camo Get( int number ) => All.FirstOrDefault( x => x.Number == number );

	/// <summary>Those that a gun has.</summary>
	public static Camo[] For( string gun ) => Mount?.GetGun( $"{gun}_mp" ) is { } kind ? All.Where( x => x.Number == 0 || kind.HasCamo( x.Number ) ).ToArray() : [];
}
