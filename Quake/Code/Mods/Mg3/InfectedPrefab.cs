namespace Quake.Mods.Mg3;

internal sealed class InfectedPrefab( string game, string first, string second, string title ) : ResourceLoader<GameMount>
{
	internal static readonly Dictionary<string, (string First, string Second, string Title)> Types = new()
	{
		["monster_army_infected"] = ("monster_army", "monster_zombie", "Infected Grunt"),
		["monster_knight_infected"] = ("monster_knight", "monster_zombie", "Infected Knight"),
		["monster_enforcer_infected"] = ("monster_enforcer", "monster_demon1", "Infected Enforcer"),
		["monster_hell_knight_infected"] = ("monster_hell_knight", "monster_demon1", "Infected Death Knight")
	};

	internal static string Item( string classname ) => $"npcs/{classname[8..]}.prefab";

	protected override object Load()
	{
		var initial = MonsterDefinition.ByClass[first];
		var next = MonsterDefinition.ByClass[second];
		var source = Host.PrefabPath( game, initial.Model, initial.Path );
		var replacement = Host.PrefabPath( game, next.Model, next.Path );
		if ( source is null || replacement is null || PrefabFile.Load( source ) is not { } prefab ) return null;
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", Host.AssetPath( game, initial.Model, "vmdl" ) );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = GameObject.Clone( prefab, Transform.Zero );
			go.BreakFromPrefab();
			go.Name = title;
			var npc = go.GetComponent<Monster>( true );
			npc.DisplayName = title;
			npc.DeathReplacement = replacement;
			if ( first != "monster_army" ) npc.Gibs = npc.Gibs.Skip( 1 ).ToArray();
		}
		return builder.Create();
	}
}
