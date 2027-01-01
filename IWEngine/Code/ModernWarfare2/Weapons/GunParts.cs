using IWEngine.ModernWarfare2.Formats;

namespace IWEngine.ModernWarfare2;

/// <summary>Everything that guns are made of, collected while the zones are looked through.</summary>
sealed class GunParts
{
	public readonly List<(string Zone, ZoneWeapon Weapon)> Weapons = [];
	public readonly Dictionary<string, (string Zone, ZoneModel Model)> Models = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>How large the models are that others see.</summary>
	readonly Dictionary<string, BBox> _bounds = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, (string Zone, ZoneAnimation Animation)> Animations = new( StringComparer.OrdinalIgnoreCase );
	public readonly Dictionary<string, string> Texts = new( StringComparer.OrdinalIgnoreCase );

	/// <param name="guest">A mission, which has much more than what matters here.</param>
	public void Add( string file, Zone zone, bool guest )
	{
		var assets = zone.Assets;
		if ( assets.Tables.TryGetValue( "mp/attachmenttable.csv", out var extras ) ) Extras = extras;
		// Some only have a model for when they fly, or none at all
		foreach ( var weapon in assets.Weapons.Values )
			if ( weapon.WorldModel is not { Length: > 0 } && GunKind.IsHandy( weapon.Name ) ) weapon.WorldModel = weapon.ProjectileModel is { Length: > 0 } flies ? flies : "weapon_c4";
		var guns = assets.Weapons.Values.Where( x => GunKind.IsGun( x ) && GunKind.IsGuest( x ) == guest ).ToArray();
		Weapons.AddRange( guns.Select( x => (file, x) ) );
		foreach ( var (name, text) in assets.Texts ) Texts.TryAdd( name, text );
		foreach ( var name in guns.SelectMany( ModelsOf ).Append( GunKind.Arms ).Where( x => x is not null ) )
			if ( assets.Models.TryGetValue( name, out var model ) ) Models.TryAdd( name, (file, model) );
		foreach ( var name in guns.SelectMany( x => new[] { x.WorldModel, x.KnifeWorldModel } ).Distinct() )
			if ( name is not null && !_bounds.ContainsKey( name ) && assets.Models.TryGetValue( name, out var outside ) && ModelPiece.Read( zone, outside ) is { Length: > 0 } pieces ) _bounds[name] = BBox.FromBoxes( pieces.Select( x => x.Bounds ) );
		foreach ( var name in guns.SelectMany( x => x.Animations.Concat( x.LeftAnimations ) ).Where( x => x is { Length: > 0 } ).Distinct() )
			if ( assets.Animations.TryGetValue( name, out var animation ) ) Animations.TryAdd( name, (file, animation) );
	}

	public BBox BoundsOf( string model ) => _bounds.TryGetValue( model, out var box ) ? box : BBox.FromPositionAndSize( Vector3.Zero, 8 );
	/// <summary>The game's words for something, or null.</summary>
	public string TextOf( string name ) => Texts.GetValueOrDefault( name ?? "" )?.Trim() is { Length: > 0 } text ? text : null;
	/// <summary>What an attachment is called in the game's own table.</summary>
	public string TitleOfExtra( string extra ) => TextOf( Extras.FirstOrDefault( x => x.Length > 4 && x[4] == extra )?[3] ) ?? extra.ToUpperInvariant();
	public string[][] Extras = [];

	/// <summary>Whether some gun needs this model.</summary>
	public bool IsUsed( string model ) => Weapons.Any( x => ModelsOf( x.Weapon ).Contains( model, StringComparer.OrdinalIgnoreCase ) );

	/// <summary>The names of all the sounds that the guns of a zone make.</summary>
	public HashSet<string> SoundsOf( string file ) => Weapons.Where( x => x.Zone == file ).SelectMany( x => x.Weapon.AllSounds.Concat( x.Weapon.Animations.Select( y => Animations.GetValueOrDefault( y ?? "" ).Animation )
		.Where( y => y is not null ).SelectMany( y => y.Events ).Select( y => GunClip.SoundOf( x.Weapon, y.Name ) ) ) ).Where( x => x is not null ).ToHashSet( StringComparer.OrdinalIgnoreCase );

	static IEnumerable<string> ModelsOf( ZoneWeapon gun ) => [gun.ViewModel, gun.WorldModel, gun.KnifeModel, gun.KnifeWorldModel, gun.RocketModel, gun.ProjectileModel, .. gun.ViewModels, .. gun.WorldModels];
}
