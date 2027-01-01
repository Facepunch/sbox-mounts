using IdTech3.Formats;

namespace IdTech3.jedi;

public abstract partial class JediMount
{
	private void RegisterOutcastPrefabs( MountContext context )
	{
		foreach ( var weapon in JediWeapons.All )
		{
			var model = OutcastWeaponModel( weapon );
			if ( !fileSystem.Exists( model ) ) continue;
			var loader = new JediWeaponLoader( weapon, modelOverride: model );
			loader.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, weapon.PrefabPath, loader );
		}
		foreach ( var preset in JediNpcPresets.Outcast )
		{
			if ( !fileSystem.Exists( JediBotProfile.CharacterSource( preset.Model ) ) ) continue;
			string weaponPath = null;
			if ( preset.Weapon is { } weaponId )
			{
				var weapon = JediWeapons.Get( weaponId );
				var weaponMount = fileSystem.Exists( OutcastWeaponModel( weapon ) ) ? Ident : "jediacademy";
				weaponPath = $"mount://{weaponMount}/{weapon.PrefabPath}";
			}
			var loader = new JediNpcLoader( preset, weaponPath );
			loader.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, preset.PrefabPath, loader );
		}
	}

	private static string OutcastWeaponModel( JediWeaponDefinition weapon ) => weapon.Id == JediWeaponId.BlasterPistol
		? "models/weapons2/imp_pistol/pistol_w.glm"
		: $"models/weapons2/{weapon.Model}";

	internal bool HasMd3Surfaces( string path ) =>
		(fileSystem.SourceOf( path ) as ZipSource)?.ReadHeader( path, 108 ) is { Length: >= 108 } header && BitConverter.ToInt32( header, 84 ) > 0;

	/// <summary>Register stable virtual resource paths; file contents remain lazy-loaded.</summary>
	private void RegisterAll( MountContext context )
	{
		var sources = fileSystem.Sources.ToList();
		var game = new GameData( this, "base", fileSystem, Profile, sources );
		shaderLibrary = game.Shaders;
		IdTech3Mount.RegisterAll( context, game, sources, registerMaps: false );

		foreach ( var path in FilePaths.OrderBy( x => x, StringComparer.Ordinal ) )
		{
			switch ( System.IO.Path.GetExtension( path ) )
			{
				case ".bsp":
					context.Add( ResourceType.Scene, path + ".scene", new MapLoader( game, path ) );
					break;
				case ".glm":
					if ( GhoulCharacter.VisibleSurfaces( GlmMesh.Parse( ReadFile( path ) ), LoadCharacterSkin( path ) ).Length > 0 )
						context.Add( ResourceType.Model, path, new GhoulCharacterResource( path ) );
					break;
			}
		}
		RegisterCharacterSkins( context );
		if ( this is JediOutcastMount )
		{
			RegisterOutcastPrefabs( context );
			return;
		}
		foreach ( var ammo in JediWeapons.All.Select( w => w.Ammo ).Where( a => a != "none" ).Distinct() )
			context.Add( ResourceType.GameResource, "ammo/" + ammo + ".ammo", new JediAmmoLoader( ammo ) );
		foreach ( var weapon in JediWeapons.All )
		{
			var loader = new JediWeaponLoader( weapon );
			loader.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, weapon.PrefabPath, loader );
		}
		var saber = JediWeapons.Get( JediWeaponId.Saber );
		foreach ( var (color, hilt) in new (JediSaberColor, string)[]
		{
			(JediSaberColor.Green, "single_1"), (JediSaberColor.Red, "single_2"),
			(JediSaberColor.Orange, "single_3"), (JediSaberColor.Yellow, "single_4"),
			(JediSaberColor.Purple, "single_5")
		} )
		{
			var loader = new JediWeaponLoader( saber, $"Lightsaber ({color})", color, hilt );
			loader.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, $"weapons/saber_{color.ToString().ToLowerInvariant()}.prefab", loader );
		}
		foreach ( var preset in JediNpcPresets.Academy )
		{
			if ( !fileSystem.Exists( JediBotProfile.CharacterSource( preset.Model ) ) ) continue;
			var loader = new JediNpcLoader( preset );
			loader.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, preset.PrefabPath, loader );
		}
		context.Add( ResourceType.Scene, "characters/preview.scene", new GhoulCharacterPreview() { Flags = ResourceFlags.DeveloperOnly } );
	}
}
