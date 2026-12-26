using System.Text.RegularExpressions;
using ModernWarfare.Formats;

namespace ModernWarfare;

/// <summary>Whom a soldier fights for.</summary>
public enum Team { None, Allies, Axis }

/// <summary>One of the game's soldiers, put together the way its scripts do.</summary>
/// <param name="Id">The game's name for him, such as "usmc_woodland_sniper": where he fights, and what he is good at.</param>
/// <param name="Models">His body and his head, if that isn't a part of it.</param>
/// <param name="Hands">The arms he sees himself with.</param>
/// <param name="Nation">Whose voice he has.</param>
sealed record SoldierKind( string Id, string[] Models, string Hands, string Nation )
{
	const string Scripts = "character/character_mp_";

	/// <summary>The soldiers that he belongs to, such as "usmc_woodland".</summary>
	public string Set => Id[..Id.LastIndexOf( '_' )];
	/// <summary>What he is good at, such as "sniper".</summary>
	public string Role => Id[(Id.LastIndexOf( '_' ) + 1)..];
	public Team Team => TeamOf( Nation );

	public string Title => $"{SetTitle} ({RoleTitle})";
	public string SetTitle => Set switch
	{
		"usmc" => "Marines",
		"usmc_woodland" => "S.A.S., Woodland",
		"sas_urban" => "S.A.S., Black Kit",
		"opforce" => "Spetsnaz, Woodland",
		"opforce_urban" => "Spetsnaz, Urban",
		"arab_regular" => "OpFor",
		_ => NationTitle( Nation )
	};
	string RoleTitle => Role switch { "assault" => "Assault", "cqb" => "Close Quarters", "specops" => "Spec Ops", "support" => "Support", "engineer" => "Engineer", "recon" => "Recon", "sniper" => "Sniper", _ => Role };

	public static Team TeamOf( string nation ) => nation is "russian" or "arab" ? Team.Axis : Team.Allies;

	/// <summary>The game's own names for the sides, in the player's language.</summary>
	public static string NationTitle( string nation )
	{
		var (text, otherwise) = nation switch { "american" => ("MP_MARINES_NAME", "Marines"), "british" => ("MP_SAS_NAME", "S.A.S."), "russian" => ("MP_SPETSNAZ_NAME", "Spetsnaz"), _ => ("MP_OPFOR_NAME", "OpFor") };
		return (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.TextOf( text ) ?? otherwise;
	}

	/// <summary>The game's colours for the sides.</summary>
	public static Color ColorOf( string nation ) => nation switch { "american" or "british" => new( 0.6f, 0.64f, 0.69f ), "russian" => new( 0.52f, 0.28f, 0.28f ), _ => new( 0.65f, 0.57f, 0.41f ) };
	public static string FlagOf( string nation ) => nation switch { "american" => "faction_128_usmc", "british" => "faction_128_sas", "russian" => "faction_128_ussr", _ => "faction_128_arab" };
	/// <summary>What the names of everything they say begin with.</summary>
	public static string VoiceOf( string nation ) => nation switch { "american" => "US", "british" => "UK", "russian" => "RU", _ => "AB" };
	/// <summary>What their music is called.</summary>
	public static string SongOf( string nation ) => nation switch { "american" => "usa", "british" => "sas", "russian" => "soviet", _ => "opfor" };

	public string ModelPath => $"mount://{GameMount.Id}/soldiers/{Id}.vmdl";
	public string HandsPath => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.FindModel( Hands ) ?? UsualHands;
	/// <summary>The arms of those who have none of their own.</summary>
	public static string UsualHands => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.FindModel( GunKind.Arms );

	public static bool IsScript( string file ) => file.StartsWith( Scripts, StringComparison.OrdinalIgnoreCase ) && file.EndsWith( ".gsc", StringComparison.OrdinalIgnoreCase );
	/// <summary>Whether a model is a part of someone.</summary>
	public static bool IsPart( string model ) => model.StartsWith( "body_mp_", StringComparison.OrdinalIgnoreCase ) || model.StartsWith( "head_mp_", StringComparison.OrdinalIgnoreCase );

	/// <param name="has">Whether the installation has a model.</param>
	public static IEnumerable<SoldierKind> ReadAll( IReadOnlyDictionary<string, string> scripts, Func<string, bool> has )
	{
		foreach ( var (file, script) in scripts.OrderBy( x => x.Key, StringComparer.OrdinalIgnoreCase ) )
		{
			var text = script[..(script.IndexOf( "precache()" ) is > 0 and var end ? end : script.Length)];
			string first( string pattern ) => Regex.Match( text, pattern + "\\s*\"([^\"]+)\"" ) is { Success: true } found ? found.Groups[1].Value.ToLowerInvariant() : null;
			var models = new[] { first( "setModel\\(" ), first( "attach\\(" ) }.Where( x => x is not null ).ToArray();
			if ( models.Length == 0 || !models.All( has ) ) continue;
			yield return new( file[Scripts.Length..^4].ToLowerInvariant(), models, first( "setViewmodel\\(" ) ?? GunKind.Arms, first( "voice\\s*=" ) ?? "american" );
		}
	}

	/// <summary>Which of some soldiers goes with a gun, like in the game.</summary>
	public static SoldierKind Fitting( SoldierKind[] set, GunKind gun )
	{
		string[] roles = gun?.Weapon switch { { BoltAction: true, IsShotgun: false } or { Scope: not null } => ["sniper"], { Class: 2 } => ["specops", "cqb"], { Class: 3 } => ["recon", "engineer"], { Class: 1 } => ["support"], _ => ["assault"] };
		return set.FirstOrDefault( x => roles.Contains( x.Role ) ) ?? set.FirstOrDefault();
	}
}

/// <summary>Who fights on a map.</summary>
/// <param name="AlliesSet">Their soldiers, see <see cref="SoldierKind.Set"/>.</param>
sealed record MapSides( string Allies, string Axis, string AlliesSet, string AxisSet )
{
	const string Table = "mp/mapsTable.csv";

	public static MapSides Of( GameMount mount, MapKind map )
	{
		var row = mount.TableOf( Table )?.FirstOrDefault( x => x.Length > 2 && x[0].Equals( map.Zone, StringComparison.OrdinalIgnoreCase ) );
		string allies = row?[1] ?? "desert", axis = row?[2] ?? "desert";
		return new( allies == "desert" ? "american" : "british", axis == "desert" ? "arab" : "russian",
			allies switch { "urban" => "sas_urban", "woodland" => "usmc_woodland", _ => "usmc" }, axis switch { "urban" => "opforce_urban", "woodland" => "opforce", _ => "arab_regular" } );
	}

	public string NationOf( Team team ) => team == Team.Axis ? Axis : Allies;

	public SoldierKind[] SoldiersOf( GameMount mount, Team team )
	{
		var own = mount.Soldiers.Where( x => x.Set == (team == Team.Axis ? AxisSet : AlliesSet) ).ToArray();
		return own.Length > 0 ? own : mount.Soldiers.Where( x => x.Team == team ).ToArray();
	}
}

/// <summary>Puts a soldier together from the models of a map that he is on.</summary>
sealed class SoldierLoader( SoldierKind who ) : ResourceLoader<GameMount>, IPrepared
{
	(ZoneBone[] Bones, ModelPiece[] Pieces)? _prepared;

	public async Task Prepare()
	{
		await GameTask.RunInThreadAsync( () =>
		{
			if ( Read() is not { } read ) return;
			foreach ( var piece in read.Pieces ) Host.Materials.Prepare( piece.Material );
			_prepared = read;
		} );
		await GameTask.MainThread();
	}

	(ZoneBone[] Bones, ModelPiece[] Pieces)? Read()
	{
		var parts = who.Models.Select( x => (Name: x, Found: Host.FindPart( x )) ).ToArray();
		if ( parts.Any( x => x.Found is null ) ) return null;
		var whole = new GunSkeleton();
		foreach ( var (name, found) in parts ) whole.Add( name, found.Value.Model.Bones, null );
		var pieces = whole.Assemble( name => parts.First( x => x.Name == name ).Found is { } part ? (part.Model.Bones, ModelPiece.Read( Host.GetZone( part.Zone ), part.Model )) : default, [] );
		return (Settle( whole.Bones, Host.SoldierRig.Bones ), pieces);
	}

	/// <summary>Everyone's face has another shape, but the animations only know one of them. Moving the bones to where they are there keeps it as it is.</summary>
	static ZoneBone[] Settle( ZoneBone[] bones, ZoneBone[] rig )
	{
		int head = Array.FindIndex( bones, x => x.Name == "j_head" );
		var own = Array.Find( rig, x => x.Name == "j_head" );
		if ( head < 0 || own.Name is null ) return bones;
		var (place, theirs) = (bones[head].Place(), own.Place());
		for ( int i = 0; i < bones.Length; i++ )
		{
			int above = bones[i].Parent;
			while ( above >= 0 && above != head ) above = bones[above].Parent;
			if ( above != head || Array.Find( rig, x => x.Name == bones[i].Name ) is not { Name: not null } same ) continue;
			var at = place.ToWorld( theirs.ToLocal( same.Place() ) );
			bones[i] = bones[i] with { Qx = at.Rotation.x, Qy = at.Rotation.y, Qz = at.Rotation.z, Qw = at.Rotation.w, X = at.Position.x, Y = at.Position.y, Z = at.Position.z };
		}
		return bones;
	}

	protected override object Load()
	{
		var read = _prepared ?? Read();
		_prepared = null;
		if ( read is not { Pieces.Length: > 0 } source ) return null;
		var builder = Model.Builder.WithName( Path );
		ModelLoader.AddBones( builder, source.Bones );
		var limbs = BodyHitboxes.Measure( source.Bones, source.Pieces );
		BodyHitboxes.AddTo( builder, limbs );
		BodyRagdoll.AddTo( builder, source.Bones, limbs );
		foreach ( var piece in source.Pieces ) builder.AddMesh( piece.ToMesh( Host.Materials ) );
		ModelLoader.AddShape( builder, source.Pieces, false );
		return builder.Create();
	}
}
