namespace IWEngine.ModernWarfare2;

// Guns with more attachments at once than the game has together. All of them are on the same model, which hides what a gun hasn't got
sealed partial class GunKind
{
	/// <summary>A gun whose name has more attachments than any of the game's own, or null when they don't go together.</summary>
	public static GunKind Mix( GameMount host, string name )
	{
		var (gun, extra) = Kit.Split( name );
		var wanted = Kit.ExtraList( extra );
		if ( wanted.Length < 2 || !name.Equals( Kit.FullName( gun, Kit.Join( wanted ) ), StringComparison.OrdinalIgnoreCase ) || wanted.Any( x => wanted.Any( y => x != y && !Kit.Fits( x, y ) ) ) ) return null;
		GunKind with( params IEnumerable<string> extras ) => host.GetOwnGun( Kit.FullName( gun, Kit.Join( extras ) ) );
		var singles = wanted.Select( x => with( x ) ).ToArray();
		if ( with() is not { } usual || singles.Any( x => x is null ) ) return null;
		// What changes how it's held or aimed has to come from one that the game has, with the right animations
		var shaping = wanted.Where( Kit.IsShaping ).ToArray();
		var body = singles.Concat( wanted.SelectMany( x => wanted.Where( y => y != x ).Select( y => with( x, y ) ) ) ).Where( x => x is not null && shaping.All( x.Parts.Extras.Contains ) ).MaxBy( x => x.Parts.Extras.Length );
		if ( body is null ) return null;
		return new()
		{
			Weapon = body.Weapon.With( name, usual.Weapon, singles.Where( x => !body.Parts.Extras.Contains( x.Parts.Extras[0] ) ).Select( x => x.Weapon ) ),
			Title = $"{usual.Title} {string.Join( " + ", singles.Select( x => x.Title.StartsWith( usual.Title ) ? x.Title[usual.Title.Length..].Trim() : x.Title ) )}",
			Clips = body.Clips,
			LeftClips = body.LeftClips,
			LeftFrame = body.LeftFrame,
			_aim = body._aim,
			Tracer = body.Tracer,
			Parts = (gun, wanted),
			Frame = body.Frame,
			GraphPath = body.GraphPath,
			LeftGraphPath = body.LeftGraphPath,
			Sort = GunSort.None,
			WorldBounds = body.WorldBounds,
			WorldMuzzle = body.WorldMuzzle
		};
	}
}
