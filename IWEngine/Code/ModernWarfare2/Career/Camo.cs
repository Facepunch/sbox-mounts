namespace IWEngine.ModernWarfare2;

/// <summary>A colour that guns can have.</summary>
/// <param name="Number">Which of the models of a gun has it, or 0 for the usual one.</param>
sealed record Camo( int Number, string Id, string Title, string About, string Icon )
{
	static string[][] _source;
	static Camo[] _all = [];

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	/// <summary>All of them, by the game's own table.</summary>
	public static Camo[] All
	{
		get
		{
			if ( Mount is not { } mount || mount.TableOf( "mp/camotable.csv" ) is not { } table || table == _source ) return _all;
			_source = table;
			string words( string name ) => mount.TextOf( name )?.Trim() ?? "";
			return _all = table.Where( x => x.Length > 4 && int.TryParse( x[0], out _ ) ).Select( x => new Camo( x[0].ToInt(), x[1], words( x[2] ), words( x[3] ), x[4] ) ).ToArray();
		}
	}

	public static Camo Get( int number ) => All.FirstOrDefault( x => x.Number == number );

	/// <summary>Those that a gun has. The game only has them for guns that come first in a class.</summary>
	public static Camo[] For( string gun ) => Mount?.GetGun( $"{gun}_mp" ) is { } kind ? All.Where( x => x.Number == 0 || kind.HasCamo( x.Number ) && Ranks.CanOpen( $"{gun} {x.Id}" ) ).ToArray() : [];
}
