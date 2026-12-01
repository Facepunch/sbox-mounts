namespace CreationEngine.Formats;

/// <summary>
/// What bows and crossbows shoot.
/// </summary>
/// <param name="FormId">Its form ID.</param>
/// <param name="EditorId">The name it's known by in the editor.</param>
/// <param name="Name">What players know it by.</param>
/// <param name="Model">Normalized path of what it's kept in, or null.</param>
/// <param name="Projectile">The form of what flies.</param>
/// <param name="IsBolt">Whether it's for crossbows.</param>
/// <param name="IsPlayable">Whether players can have it.</param>
/// <param name="Damage">How much it adds to that of the weapon.</param>
public sealed record AmmoForm( uint FormId, string EditorId, string Name, string Model, uint Projectile, bool IsBolt, bool IsPlayable, float Damage );

/// <summary>
/// How a projectile moves.
/// </summary>
public enum SkyrimProjectileType
{
	Missile = 1,
	Beam = 4,
	Arrow = 64,
}

/// <summary>
/// Something that flies.
/// </summary>
/// <param name="Type">How it moves.</param>
/// <param name="Model">Normalized path, or null.</param>
/// <param name="Gravity">How much of the world's gravity it feels.</param>
/// <param name="Speed">In units a second.</param>
/// <param name="Range">How far it gets.</param>
/// <param name="Light">The form of the light it gives off, or zero.</param>
/// <param name="Explosion">The form of what happens as it hits something, or zero.</param>
/// <param name="Sound">The form of what it sounds like, or zero.</param>
public sealed record ProjectileForm( SkyrimProjectileType Type, string Model, float Gravity, float Speed, float Range, uint Light, uint Explosion, uint Sound );

/// <summary>
/// What happens all around somewhere.
/// </summary>
/// <param name="Enchantment">The form of what it does to those inside it, or zero.</param>
/// <param name="Light">The form of the light it gives off, or zero.</param>
/// <param name="Sound">The form of what it sounds like, or zero.</param>
/// <param name="Damage">How much it hurts, apart from its enchantment.</param>
/// <param name="Radius">How far it reaches.</param>
public sealed record ExplosionForm( uint Enchantment, uint Light, uint Sound, float Damage, float Radius );

/// <summary>
/// What a kind of magic does.
/// </summary>
/// <param name="Hurts">Whether it takes health away.</param>
/// <param name="Projectile">The form of what carries it, or zero.</param>
/// <param name="Explosion">The form of what happens where that hits, or zero.</param>
/// <param name="Impacts">The form of what that hitting something sounds like, or zero.</param>
/// <param name="ChargeSound">The form of the sound of it being readied, or zero.</param>
/// <param name="ReleaseSound">The form of the sound of it being let go, or zero.</param>
public sealed record MagicEffectForm( bool Hurts, uint Projectile, uint Explosion, uint Impacts, uint ChargeSound, uint ReleaseSound );

/// <summary>
/// What an enchantment does, along with how much.
/// </summary>
/// <param name="IsContinuous">Whether it goes on for as long as it's used, in which case it's as much for every second.</param>
/// <param name="IsAimed">Whether it's for whoever it hits.</param>
/// <param name="ChargeTime">How long it takes to be ready.</param>
/// <param name="Effects">The forms of its effects.</param>
public sealed record EnchantmentForm( bool IsContinuous, bool IsAimed, float ChargeTime, IReadOnlyList<(uint Effect, float Magnitude)> Effects );

/// <summary>
/// What a staff does.
/// </summary>
/// <param name="Projectile">What it lets go of.</param>
/// <param name="Effect">What that does.</param>
/// <param name="Damage">How much it hurts, for every second if it goes on.</param>
/// <param name="IsContinuous">Whether it goes on for as long as it's used.</param>
/// <param name="ChargeTime">How long it takes to be ready.</param>
public sealed record StaffSpell( ProjectileForm Projectile, MagicEffectForm Effect, float Damage, bool IsContinuous, float ChargeTime );

public sealed partial class SkyrimPlugins
{
	const uint Detrimental = 1 << 2;
	const int HealthValue = 24;

	readonly Dictionary<uint, AmmoForm> ammo = [];
	readonly Dictionary<uint, ProjectileForm> projectiles = [];
	readonly Dictionary<uint, ExplosionForm> explosions = [];
	readonly Dictionary<uint, MagicEffectForm> magicEffects = [];
	readonly Dictionary<uint, EnchantmentForm> enchantments = [];

	/// <summary>How much actors with a combat style are inclined to fight up close, from afar and with a staff.</summary>
	readonly Dictionary<uint, (float Melee, float Ranged, float Staff)> combatStyles = [];

	/// <summary>Arrows and bolts by form ID.</summary>
	public IReadOnlyDictionary<uint, AmmoForm> Ammo => ammo;

	public IReadOnlyDictionary<uint, ProjectileForm> Projectiles => projectiles;
	public IReadOnlyDictionary<uint, ExplosionForm> Explosions => explosions;

	/// <summary>
	/// Read everything about what weapons shoot.
	/// </summary>
	/// <param name="plugin">The plugin to read.</param>
	/// <param name="text">Gives the text of a field.</param>
	/// <param name="each">Reads each record of a type.</param>
	void ReadRanged( Plugin plugin, Func<PluginField, string> text, Action<string, Action<PluginEntry, List<PluginField>>> each )
	{
		uint FormAt( PluginField field, int offset ) => plugin.FormId( field with { Data = field.Data[offset..] } );
		uint Form( List<PluginField> fields, string type ) => fields.FirstOrDefault( x => x.Type == type ) is { Type: not null } field ? plugin.FormId( field ) : 0;

		each( "AMMO", ( record, fields ) =>
		{
			const uint NonPlayable = 1 << 1, NonBolt = 1 << 2;

			var model = fields.FirstOrDefault( x => x.Type == "MODL" );
			if ( fields.FirstOrDefault( x => x.Type == "DATA" ) is not { Type: not null, Data.Length: >= 12 } data )
				return;

			uint flags = data.UInt32( 4 );
			var name = fields.FirstOrDefault( x => x.Type == "FULL" );
			ammo[record.FormId] = new AmmoForm( record.FormId, FieldString( fields, "EDID" ) ?? "", name.Type is null ? "" : text( name ).Trim(), model.Type is null ? null : model.MeshPath(),
				FormAt( data, 0 ), (flags & NonBolt) == 0, (flags & NonPlayable) == 0, data.Single( 8 ) );
		} );

		each( "PROJ", ( record, fields ) =>
		{
			var model = fields.FirstOrDefault( x => x.Type == "MODL" );
			if ( fields.FirstOrDefault( x => x.Type == "DATA" ) is { Type: not null, Data.Length: >= 44 } data )
			{
				projectiles[record.FormId] = new ProjectileForm( (SkyrimProjectileType)data.UInt16( 2 ), model.Type is null ? null : model.MeshPath(),
					data.Single( 4 ), data.Single( 8 ), data.Single( 12 ), FormAt( data, 16 ), FormAt( data, 36 ), FormAt( data, 40 ) );
			}
		} );

		each( "EXPL", ( record, fields ) =>
		{
			if ( fields.FirstOrDefault( x => x.Type == "DATA" ) is { Type: not null, Data.Length: >= 36 } data )
				explosions[record.FormId] = new ExplosionForm( Form( fields, "EITM" ), FormAt( data, 0 ), FormAt( data, 4 ), data.Single( 28 ), data.Single( 32 ) );
		} );

		each( "MGEF", ( record, fields ) =>
		{
			// The archetypes of effects that change a value: plainly, absorbing it, and along with another.
			const uint ValueModifier = 0, Absorb = 4, DualValueModifier = 5;
			const uint Charge = 1, Release = 3;

			if ( fields.FirstOrDefault( x => x.Type == "DATA" ) is not { Type: not null, Data.Length: >= 104 } data )
				return;

			uint Sound( uint type ) => fields.Where( x => x.Type == "SNDD" ).SelectMany( x => Enumerable.Range( 0, x.Data.Length / 8 ).Select( i => (Type: x.UInt32( i * 8 ), Form: FormAt( x, i * 8 + 4 )) ) )
				.FirstOrDefault( x => x.Type == type ).Form;
			uint archetype = data.UInt32( 64 );
			bool hurts = data.Int32( 68 ) == HealthValue && (archetype == Absorb || archetype is ValueModifier or DualValueModifier && (data.UInt32() & Detrimental) != 0);
			magicEffects[record.FormId] = new MagicEffectForm( hurts, FormAt( data, 72 ), FormAt( data, 76 ), FormAt( data, 100 ), Sound( Charge ), Sound( Release ) );
		} );

		each( "ENCH", ( record, fields ) =>
		{
			const uint Concentration = 2, Aimed = 2;

			if ( fields.FirstOrDefault( x => x.Type == "ENIT" ) is not { Type: not null, Data.Length: >= 28 } data )
				return;

			var effects = new List<(uint, float)>();
			uint effect = 0;
			foreach ( var field in fields )
			{
				if ( field.Type == "EFID" ) effect = plugin.FormId( field );
				if ( field.Type == "EFIT" ) effects.Add( (effect, field.Single()) );
			}
			enchantments[record.FormId] = new EnchantmentForm( data.UInt32( 8 ) == Concentration, data.UInt32( 16 ) == Aimed, data.Single( 24 ), effects );
		} );

		each( "CSTY", ( record, fields ) =>
		{
			if ( fields.FirstOrDefault( x => x.Type == "CSGD" ) is { Type: not null, Data.Length: >= 36 } data )
				combatStyles[record.FormId] = (data.Single( 12 ), data.Single( 20 ), data.Single( 32 ));
		} );
	}

	/// <summary>
	/// Have what's shot look like what's made for that. Stalhrim arrows name their quiver by mistake.
	/// </summary>
	/// <param name="exists">Whether there's a file.</param>
	public void FixProjectiles( Func<string, bool> exists )
	{
		const string Extension = ".nif";

		foreach ( var form in ammo.Values )
		{
			if ( form.Model is null || !projectiles.TryGetValue( form.Projectile, out var projectile ) || projectile.Model != form.Model )
				continue;

			var path = $"{form.Model[..^Extension.Length]}projectile{Extension}";
			if ( exists( path ) )
				projectiles[form.Projectile] = projectile with { Model = path };
		}
	}

	/// <summary>
	/// What a staff does, or null if that's not something that flies and hurts.
	/// </summary>
	public StaffSpell FindSpell( WeaponForm weapon )
	{
		if ( weapon.Type != SkyrimWeaponType.Staff || !enchantments.TryGetValue( weapon.Enchantment, out var enchantment ) || !enchantment.IsAimed )
			return null;

		foreach ( var (id, magnitude) in enchantment.Effects )
		{
			// Others are only seen by effects that aren't there yet.
			if ( magicEffects.TryGetValue( id, out var effect ) && effect.Hurts && magnitude > 0
				&& projectiles.TryGetValue( effect.Projectile, out var projectile ) && projectile.Type is SkyrimProjectileType.Missile or SkyrimProjectileType.Beam )
				return new StaffSpell( projectile, effect, magnitude, enchantment.IsContinuous, enchantment.ChargeTime );
		}
		return null;
	}

	/// <summary>How much an explosion hurts, along with what it's enchanted with.</summary>
	public float DamageOf( ExplosionForm explosion ) => explosion.Damage + (enchantments.TryGetValue( explosion.Enchantment, out var enchantment )
		? enchantment.Effects.Where( x => magicEffects.TryGetValue( x.Effect, out var effect ) && effect.Hurts ).Sum( x => x.Magnitude ) : 0);

	/// <summary>The sound with a name that animations know it by, or null.</summary>
	public SoundForm FindSound( string name ) => sounds.GetValueOrDefault( soundNames.GetValueOrDefault( name ?? "" ) );

	/// <summary>
	/// The weapons that an actor carries, from the one it's the most inclined to use on.
	/// </summary>
	public IEnumerable<WeaponForm> FindWeapons( ActorForm actor )
	{
		var style = combatStyles.GetValueOrDefault( actor.CombatStyle, (1, 1, 1) );
		return ItemsOf( actor, x => weapons.TryGetValue( x, out var weapon ) && weapon.Model is not null && (weapon.IsMelee || weapon.IsRanged) ? weapon : null ).OrderByDescending( Score );

		float Score( WeaponForm weapon ) => weapon.Type switch
		{
			SkyrimWeaponType.Staff => (FindSpell( weapon )?.Damage ?? 0) * style.Staff,
			SkyrimWeaponType.Bow or SkyrimWeaponType.Crossbow => weapon.Damage * style.Ranged,
			_ => weapon.Damage * style.Melee
		};
	}

	/// <summary>The best of the arrows or bolts that an actor carries, or null if there are none.</summary>
	public AmmoForm FindAmmo( ActorForm actor, bool isBolt ) =>
		ItemsOf( actor, x => ammo.TryGetValue( x, out var form ) && form.IsBolt == isBolt ? form : null ).MaxBy( x => x.Damage );

	/// <summary>What an actor carries of something, taking the first of anything that's left to chance.</summary>
	IEnumerable<T> ItemsOf<T>( ActorForm actor, Func<uint, T> get ) where T : class
	{
		return actor.Items.Concat( outfits.GetValueOrDefault( actor.Outfit, [] ) ).SelectMany( x => Find( x, 0 ) );

		T[] Find( uint item, int depth )
		{
			if ( get( item ) is { } found )
				return [found];
			if ( depth > MaxTemplateDepth || !leveledLists.TryGetValue( item, out var list ) )
				return [];
			var items = list.Select( x => Find( x, depth + 1 ) );
			return sets.Contains( item ) ? items.SelectMany( x => x ).ToArray() : items.FirstOrDefault( x => x.Length > 0 ) ?? [];
		}
	}
}
