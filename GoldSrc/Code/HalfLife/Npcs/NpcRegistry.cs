namespace GoldSrc.HalfLife;

internal sealed class NpcRegistry
{
	readonly string _mount;
	readonly (TypeDescription Component, NpcDefinitionAttribute Definition)[] _entries;
	readonly Dictionary<string, NpcDefinitionAttribute> _models = new( System.StringComparer.OrdinalIgnoreCase );

	internal bool HasEntries => _entries.Length > 0;

	internal NpcRegistry( string mount, string fallbackMount = null )
	{
		_mount = mount;
		_entries = Game.TypeLibrary.GetTypes<Component>()
			.Select( type => (Component: type, Definition: type.GetAttribute<NpcDefinitionAttribute>()) )
			.Where( entry => entry.Definition is { } definition &&
				(definition.Mount == mount || fallbackMount is not null && definition.Mount == fallbackMount) )
			.OrderByDescending( entry => entry.Definition.Mount == mount )
			.ToArray();

		// Within each mount, prefer live NPC hitbox materials over corpse or deployment definitions.
		foreach ( var entry in _entries.GroupBy( entry => entry.Definition.Mount )
			.SelectMany( group => group.OrderByDescending( entry => entry.Component.TargetType.IsAssignableTo( typeof( Npc ) ) ) ) )
		{
			_models.TryAdd( $"models/{entry.Definition.Model}.mdl", entry.Definition );
			foreach ( var model in entry.Definition.ModelVariants )
				_models.TryAdd( $"models/{model}.mdl", entry.Definition );
		}
	}

	internal NpcDefinitionAttribute FindModel( string path ) => _models.GetValueOrDefault( path );

	internal void Mount( MountContext context, IReadOnlyDictionary<string, string> models, IReadOnlyDictionary<string, string> originals )
	{
		var names = new HashSet<string>( System.StringComparer.OrdinalIgnoreCase );
		foreach ( var group in _entries.GroupBy( entry => entry.Definition.Mount ) )
		{
			var available = group.Where( entry => models.ContainsKey( $"models/{entry.Definition.Model}.mdl" ) ).ToArray();
			// Claim primary names before aliases in the same mount. Local definitions take priority over fallback definitions.
			foreach ( var (component, definition) in available )
			{
				var path = $"models/{definition.Model}.mdl";
				var model = models[path];
				var projectilePath = $"models/{definition.ProjectileModel}.mdl";
				var projectile = models.GetValueOrDefault( projectilePath );
				var hasBoth = originals.TryGetValue( path, out var original ) && original != model;
				var show = group.Key == _mount && definition.ShowInSpawnMenu;
				Add( context, names, definition.ClassName, new( component, definition, model, projectile, hasBoth ? "HD" : null ), show );
				if ( hasBoth )
					Add( context, names, $"sd/{definition.ClassName}", new( component, definition, original, originals.GetValueOrDefault( projectilePath ) ?? projectile, "SD" ), show );
			}

			foreach ( var (component, definition) in available )
			{
				var model = models[$"models/{definition.Model}.mdl"];
				var projectile = models.GetValueOrDefault( $"models/{definition.ProjectileModel}.mdl" );
				foreach ( var alias in definition.Aliases )
					Add( context, names, alias, new( component, definition, model, projectile ) );
				foreach ( var variant in definition.ClassNameVariants )
					Add( context, names, variant, new( component, definition, model, projectile, className: variant ) );
			}
		}

		static void Add( MountContext mount, HashSet<string> names, string name, NpcPrefabLoader loader, bool showInMenu = false )
		{
			if ( !names.Add( name ) ) return;
			if ( showInMenu ) loader.Tags.Add( "npc" );
			mount.Add( ResourceType.PrefabFile, $"entities/npcs/{name}.prefab", loader );
		}
	}
}
