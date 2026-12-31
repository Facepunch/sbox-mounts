using IWEngine.CallOfDuty4.Formats;

namespace IWEngine.CallOfDuty4;

/// <summary>Everything that guns are made of, collected while the zones are looked through.</summary>
sealed class GunParts
{
	public readonly List<(string Zone, ZoneWeapon Weapon)> Weapons = [];
	public readonly Dictionary<string, (string Zone, ZoneModel Model)> Models = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>What the models that others see are made of. There are only a few, and they're small.</summary>
	public readonly Dictionary<string, ModelPiece[]> Outsides = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, (string Zone, ZoneAnimation Animation)> Animations = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, string> Texts = new( StringComparer.OrdinalIgnoreCase );

	public void Add( string file, Zone zone, bool guest )
	{
		var assets = zone.Assets;
		var guns = assets.Weapons.Values.Where( x => GunKind.IsGun( x ) && (!guest || GunKind.IsGuest( x )) ).ToArray();
		Weapons.AddRange( guns.Select( x => (file, x) ) );
		foreach ( var (name, text) in assets.Texts ) Texts.TryAdd( name, text );
		// The placeholder's models are in another zone, which gets read later
		var wanted = guns.Concat( Weapons.Select( x => x.Weapon ).Where( x => x.Name == GunKind.Placeholder ) ).Distinct().ToArray();
		foreach ( var name in wanted.SelectMany( ModelsOf ).Append( GunKind.Arms ).Where( x => x is not null ) )
			if ( assets.Models.TryGetValue( name, out var model ) ) Models.TryAdd( name, (file, model) );
		foreach ( var name in wanted.SelectMany( x => new[] { x.WorldModel, x.KnifeWorldModel } ).Distinct() )
			if ( name is not null && !Outsides.ContainsKey( name ) && assets.Models.TryGetValue( name, out var outside ) && ModelPiece.Read( zone, outside ) is { Length: > 0 } pieces ) Outsides[name] = pieces;
		foreach ( var name in guns.SelectMany( x => x.Animations ).Where( x => x is { Length: > 0 } ).Distinct() )
			if ( assets.Animations.TryGetValue( name, out var animation ) ) Animations.TryAdd( name, (file, animation) );
	}

	static IEnumerable<string> ModelsOf( ZoneWeapon gun ) => [gun.ViewModel, gun.WorldModel, gun.KnifeModel, gun.KnifeWorldModel, gun.RocketModel, gun.ProjectileModel, .. gun.ViewModels, .. gun.WorldModels];

	/// <summary>Whether some gun needs this model.</summary>
	public bool IsUsed( string model ) => Weapons.Any( x => ModelsOf( x.Weapon ).Contains( model, StringComparer.OrdinalIgnoreCase ) );

	/// <summary>The names of all the sounds that the guns of a zone make.</summary>
	public HashSet<string> SoundsOf( string file ) => Weapons.Where( x => x.Zone == file ).SelectMany( x => x.Weapon.AllSounds.Concat( x.Weapon.Animations.Select( y => Animations.GetValueOrDefault( y ?? "" ).Animation )
		.Where( y => y is not null ).SelectMany( y => y.Events ).Select( y => GunClip.SoundOf( x.Weapon, y.Name ) ) ) ).Where( x => x is not null ).ToHashSet( StringComparer.OrdinalIgnoreCase );
}
