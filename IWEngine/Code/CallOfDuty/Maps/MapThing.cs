namespace IWEngine.CallOfDuty;

/// <summary>Something that a map has for some kinds of matches only, the way the game's own map files tell about it.</summary>
/// <param name="Blocks">The blocks that it's made of, for areas and parts of the level. From the thing's own place.</param>
sealed record MapThing( Dictionary<string, string> Keys, Transform At, AreaBlock[] Blocks )
{
	public string this[string key] => Keys.GetValueOrDefault( key );
	public string Class => this["classname"];
	public string Name => this["targetname"];
	public string Target => this["target"];

	/// <summary>What the game's scripts put up by themselves, when a match needs it.</summary>
	public bool IsGoal => Name is { } name && (name is "hqradio" or "retrieval_objective" or "gmi_base" || name.StartsWith( "ctf_flag_" ) || name.Length > 5 && name.StartsWith( "flag" ) && char.IsDigit( name[4] ) && name[5] == '_' && Class == "script_model");
	/// <summary>One of the bunkers of Base Assault. Every other kind of match only has what's left of them.</summary>
	public bool IsBase => Name == "gmi_base";
	public string BaseModel => Model.Replace( "_predmg", "" ).Replace( "_dmg", "" ).Replace( "_rubble", "" );
	public string Ruin => $"{BaseModel}_dmg";
	public bool IsBomb => this["model"]?.Replace( '\\', '/' ).StartsWith( "xmodel/mp_bomb", StringComparison.OrdinalIgnoreCase ) == true;
	/// <summary>Something that an explosion leaves behind, or takes away.</summary>
	public string Exploder => this["script_exploder"];

	/// <summary>Whether it's a part of a kind of match, by the names that maps have for those.</summary>
	public bool Belongs( string[] kinds ) => this["script_gameobjectname"] is not { } own || own.Split( ' ', StringSplitOptions.RemoveEmptyEntries ).Any( x => kinds.Contains( x ) );

	public string Model => this["model"] is { } model && model.Replace( '\\', '/' ) is var path && path.StartsWith( "xmodel/" ) ? path["xmodel/".Length..] : null;

	public BBox Around => Blocks.Length == 0 ? new BBox( At.Position - 32, At.Position + 32 ) : BBox.FromBoxes( Blocks.Select( x => x.Around ) ).Translate( At.Position );
	public Vector3 Middle => Around.Center;

	/// <param name="more">How much further around than the map says.</param>
	public bool Holds( Vector3 at, float more = 0 ) => more > 0 ? Around.Grow( more ).Contains( at ) : Blocks.Any( x => x.Holds( at - At.Position ) );
}
