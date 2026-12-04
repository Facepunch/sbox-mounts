namespace Diesel;

public sealed partial class PaydayMount
{
	readonly Dictionary<string, PaydayViewAssets> viewAssets = [];
	internal PaydayViewAssets ViewAssets => GetViewAssets( "amcar4" );
	internal Dictionary<string, WeaponAudio> WeaponAudio { get; } = [];
	internal Dictionary<string, PaydayCharacter> Characters { get; } = [];

	internal PaydayViewAssets GetViewAssets( string id )
	{
		if ( !viewAssets.TryGetValue( id, out var assets ) )
			viewAssets[id] = assets = new PaydayViewAssets( Database, BrowserMaterials, WeaponDefinition.Get( id ) );
		return assets;
	}

	void RegisterWeapons( MountContext context )
	{
		var banks = WeaponDefinition.All.Select( w => w.Bank ).Distinct( StringComparer.Ordinal )
			.Where( name => soundBanks.ContainsKey( $"weapon_{name}" ) )
			.ToDictionary( name => name, name => soundBanks[$"weapon_{name}"], StringComparer.Ordinal );
		var registeredSounds = new HashSet<string>( StringComparer.Ordinal );
		foreach ( var definition in WeaponDefinition.All )
		{
			try
			{
				if ( !banks.ContainsKey( definition.Bank ) ) throw new InvalidDataException( $"Missing readable weapon bank: {definition.Bank}" );
				var audio = new WeaponAudio( Database, definition, banks );
				WeaponAudio[definition.Id] = audio;
				foreach ( var (sound, bank) in audio.Events )
					if ( registeredSounds.Add( sound ) )
						context.Add( ResourceType.GameResource, PaydayWeaponSoundLoader.EventPath( sound ), new PaydayWeaponSoundLoader( sound, bank ) );
				context.Add( ResourceType.GameResource, definition.Ammo, new PaydayAmmoLoader( definition ) );
				context.Add( ResourceType.Texture, definition.Icon, new PaydayWeaponIconLoader( definition ) );
				context.Add( ResourceType.PrefabFile, definition.View, new PaydayWeaponPrefabLoader( definition, view: true ) );
				context.Add( ResourceType.PrefabFile, definition.WorldPrefab, new PaydayWeaponPrefabLoader( definition, world: true ) );
				var weapon = new PaydayWeaponPrefabLoader( definition );
				weapon.Tags.Add( "weapon" );
				context.Add( ResourceType.PrefabFile, definition.Root, weapon );
			}
			catch ( Exception e ) { IndexError( context, $"weapon {definition.Id}", e ); }
		}
	}

	void RegisterNpcs( MountContext context )
	{
		foreach ( var definition in NpcDefinition.All )
		{
			context.Add( ResourceType.Model, definition.Model, new PaydayCharacterLoader( definition ) );
			var npc = new PaydayNpcPrefabLoader( definition );
			npc.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, definition.Prefab, npc );
		}
		var alarm = new PaydayAlarmPrefabLoader();
		alarm.Tags.Add( "entity" );
		context.Add( ResourceType.PrefabFile, "entities/interactive/alarm_phone.prefab", alarm );
	}

	void ClearEntities()
	{
		viewAssets.Clear();
		WeaponAudio.Clear();
		Characters.Clear();
	}
}
