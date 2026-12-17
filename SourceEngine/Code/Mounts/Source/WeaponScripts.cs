using System;

namespace Source1;

public abstract partial class SourceGameMount
{
	private void ReadWeaponScripts( MountContext context, FileIndex files )
	{
		files.Weapons.Clear();
		files.WeaponClasses.Clear();
		var skill = ReadSkillConfigs( context, files );
		var ammoResources = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var waveEvents = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var iconFile = WeaponIconLookup( files.Files );
		var hudFonts = new Lazy<HudFonts>( () => ReadHudFonts( files ) );
		foreach ( var entry in WeaponScriptFiles( files ) )
		{
			try
			{
				using var stream = entry.Value.Open();
				var bytes = new byte[checked((int)stream.Length)];
				stream.ReadExactly( bytes );
				var root = ParseWeaponScript( WeaponScript.Decode( bytes, entry.Key, WeaponScriptKey ), entry.Key );
				foreach ( var (path, hud, data) in WeaponDefinitions( root, entry.Key, skill ) )
				{
					data.Icon = MountWeaponIcon( context, files, path, SourceHudTexture.Read( root, hud ), hudFonts )
						?? MountWeaponIcon( context, files, path, SourceHudTexture.Read( root, hud + "_s" ), hudFonts )
						?? MountScriptIcon( context, path, root );
					if ( data.Icon is null && iconFile?.Invoke( data.ClassName ) is { } icon && files.Files.ContainsKey( icon ) )
						data.Icon = $"mount://{Ident}/{icon}.vtex";
					data.PrimaryAmmoResource = AmmoResource( context, data.PrimaryAmmo, data );
					data.SecondaryAmmoResource = AmmoResource( context, data.SecondaryAmmo );
					RegisterWeaponSounds( context, data, entry.Key, waveEvents );
					context.Add( ResourceType.Text, path + ".json", new WeaponScriptLoader( data ) );
					files.WeaponClasses[data.ClassName] = data;
					foreach ( var model in new[] { data.ViewModel, data.WorldModel }.Where( x => x is not null ).Distinct() )
					{
						if ( !files.Weapons.TryGetValue( model, out var definitions ) ) files.Weapons.Add( model, definitions = [] );
						definitions.Add( data );
					}
				}
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
			{
				Log.Trace( $"{Title}: weapon script '{entry.Key}' was not imported: {e.Message}" );
			}
		}

		string AmmoResource( MountContext context, string name, SourceModelWeaponData weapon = null )
		{
			if ( string.IsNullOrEmpty( name ) ) return null;
			var (title, limit) = AmmoDefaults( name );
			if ( (weapon?.PrimaryReserveMax ?? skill.AmmoCapacity( name ) ?? limit ) is not { } capacity ) return null;
			var pool = weapon?.PrimaryReserveMax is null ? name : weapon.ClassName;
			var path = $"scripts/ammo/{Uri.EscapeDataString( pool.ToLowerInvariant() )}.ammo";
			if ( ammoResources.Add( path ) ) context.Add( ResourceType.GameResource, path, new AmmoLoader( title, capacity ) );
			return $"mount://{Ident}/{path}";
		}
	}

	private static SkillConfig ReadSkillConfigs( MountContext context, FileIndex files )
	{
		var skill = new SkillConfig();
		// Expose supplemental game settings independently. Importing an Episode's
		// resources must not replace the base game's weapon balance globally.
		foreach ( var entry in files.Files.Where( x => x.Key.StartsWith( "cfg/skill", StringComparison.OrdinalIgnoreCase )
			&& x.Key.EndsWith( ".cfg", StringComparison.OrdinalIgnoreCase ) ) )
		{
			var values = SkillConfig.Parse( entry.Value.ReadText() );
			if ( entry.Key.Equals( "cfg/skill.cfg", StringComparison.OrdinalIgnoreCase ) ) skill = values;
			if ( values.Values.Count > 0 ) context.Add( ResourceType.Text, entry.Key + ".json", new SkillConfigLoader( values ) );
		}
		return skill;
	}

	private void RegisterWeaponSounds( MountContext context, SourceModelWeaponData data, string script, HashSet<string> registered )
	{
		foreach ( var (role, sound) in data.Sounds.ToArray() )
		{
			var path = $"sounds/events/{Uri.EscapeDataString( sound.ToLowerInvariant() )}.sound";
			if ( sound.EndsWith( ".wav", StringComparison.OrdinalIgnoreCase ) || sound.EndsWith( ".mp3", StringComparison.OrdinalIgnoreCase ) || sound.EndsWith( ".ogg", StringComparison.OrdinalIgnoreCase ) )
			{
				var definition = ResolveSurfaceSound( SourceSoundDefinition.FromWave( sound, script ) );
				if ( definition is null )
				{
					data.Sounds.Remove( role );
					continue;
				}
				if ( registered.Add( path ) ) context.Add( ResourceType.GameResource, path, new SurfaceSoundLoader( definition ) );
			}
			data.Sounds[role] = $"mount://{Ident}/{path}";
		}
	}

	protected internal virtual bool KeepAttackCooldown( BaseCombatWeapon weapon ) => false;
	protected internal virtual bool ResetFireOnHolsteredReload => false;
	protected internal virtual bool UseDrawSequenceDuration => false;
	/// <summary>Whether the viewmodels' ACT_VM_IDLE_TO_IS / IS_IDLE / IS_TO_IDLE / PRIMARYATTACK_IS clips play while a weapon is zoomed.</summary>
	protected internal virtual bool UsesZoomClips => false;
	/// <summary>Whether a weapon's ACT_VM_PICKUP inspection plays the first time it is drawn.</summary>
	protected internal virtual bool PlaysPickupClip => false;
	/// <summary>Whether a thrown frag grenade glows red at its fuse and trails behind it, as Half-Life 2's does.</summary>
	protected internal virtual bool GrenadeFuseGlow => true;
	/// <summary>Whether pulling a grenade's pin plays the script's special1 sound, with its throw playing single_shot.</summary>
	protected internal virtual bool PinPullSound => false;
	/// <summary>The sound a rocket loops in flight.</summary>
	protected internal virtual string RocketLoopSound => "Missile.Ignite";
	/// <summary>An animation event of a reload clip at which the magazine is filled, rather than at the end of the clip.</summary>
	protected internal virtual bool IsReloadFillEvent( SourceModelSequenceData.Event e ) => false;

	protected internal virtual BaseAmmoResource CreateAmmoResource() => new();

	internal virtual ShellEjection ReadBrassEvent( SourceModelSequenceData.Event e ) => null;

	internal virtual bool DrawMuzzleFlash( string type, GameObject attachment, bool firstPerson, float scale ) => false;

	internal virtual SourceModelWeaponData CreateWeaponData( VmtParameters script ) => new();

	internal virtual SourceModelWeaponData CreateWeaponData( VmtParameters script, VmtNode root ) => CreateWeaponData( script );

	/// <summary>Sound events a game keeps outside sound scripts, such as Titanfall 2's Miles banks, after its weapon scripts are read.</summary>
	private protected virtual void MountGameSounds( MountContext context, IEnumerable<SourceModelWeaponData> weapons ) { }

	/// <summary>Reads one weapon script's <c>WeaponData</c> block. Titanfall 2's scripts use their own keys.</summary>
	private protected virtual SourceModelWeaponData ReadWeaponScript( VmtNode root, string path, SkillConfig skill ) => WeaponScript.Read( root, path, skill, this );

	private protected virtual IEnumerable<(string Path, string Hud, SourceModelWeaponData Data)> WeaponDefinitions( VmtNode root, string path, SkillConfig skill )
	{
		if ( ReadWeaponScript( root, path, skill ) is { } data ) yield return (path, "weapon", data);
	}

	internal virtual void ApplyWeaponDefaults( BaseCombatWeapon weapon, WeaponSetup setup, string worldModel ) { }

	/// <summary>The ICE key of this game's encrypted <c>.ctx</c> weapon scripts, if it ships any.</summary>
	protected virtual string WeaponScriptKey => null;

	/// <summary>The pickup title and fallback reserve limit for a weapon script's ammo type.</summary>
	private protected virtual (string Title, int? Capacity) AmmoDefaults( string ammo ) => (ammo.ToTitleCase(), null);

	internal virtual Func<string, string> WeaponIconLookup( IReadOnlyDictionary<string, SourceFile> files ) => null;

	/// <summary>Reads a weapon script's root block. Black Mesa's scripts are DMX text, not KeyValues.</summary>
	private protected virtual VmtNode ParseWeaponScript( string text, string path ) => WeaponScript.Parse( text, path, WeaponScriptBlock( path ) );

	private protected virtual bool AdditionalWeaponScript( string path ) => false;
	private protected virtual string WeaponScriptBlock( string path ) => "WeaponData";

	protected virtual string WeaponScriptPrefix => "scripts/weapon_";

	internal virtual string WeaponHoldName( string name, SourceModelWeaponData script ) => null;
	internal virtual Transform? WeaponHoldAnchor( Model model ) =>
		(model.Bones.GetBone( "ValveBiped.weapon_bone" ) ?? model.Bones.GetBone( "ValveBiped.weapon_bone_left" ))?.LocalTransform;

	internal string WeaponScriptClass( string name )
	{
		var prefix = Path.GetFileName( WeaponScriptPrefix );
		if ( string.IsNullOrEmpty( prefix ) ) prefix = "weapon_";
		return name.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ? name : prefix + name;
	}

	// Source reads a plain .txt script in preference to its encrypted .ctx counterpart.
	private IEnumerable<KeyValuePair<string, SourceFile>> WeaponScriptFiles( FileIndex files )
	{
		var prefix = WeaponScriptPrefix;
		return files.Files.Where( x => AdditionalWeaponScript( x.Key ) || x.Key.StartsWith( prefix, StringComparison.OrdinalIgnoreCase )
			&& x.Key.IndexOf( '/', prefix.Length ) < 0
			&& (x.Key.EndsWith( ".txt", StringComparison.OrdinalIgnoreCase )
				|| (WeaponScriptKey is not null && x.Key.EndsWith( ".ctx", StringComparison.OrdinalIgnoreCase ) && !files.Files.ContainsKey( Path.ChangeExtension( x.Key, ".txt" ) ))) )
			.OrderBy( x => x.Key );
	}

	internal SourceModelWeaponData FindWeaponScript( string view, string world, string fallback, string weaponClass = null )
	{
		using var files = AcquireIndex();
		// A prefab can replace both script models, or share them with another weapon.
		if ( weaponClass is not null && files.WeaponClasses.TryGetValue( weaponClass, out var exact ) ) return exact;
		return Find( view ) ?? Find( world ) ?? Find( fallback );

		SourceModelWeaponData Find( string model )
		{
			if ( model is null || !files.Weapons.TryGetValue( model, out var scripts ) ) return null;
			// NPC weapons can share a viewmodel with a player weapon.
			return scripts.Find( x => x.WorldModel == world )
				?? scripts.Find( x => x.ClassName.StartsWith( "weapon_", StringComparison.OrdinalIgnoreCase )
					&& x.ViewModel?.EndsWith( "/v_" + x.ClassName["weapon_".Length..] + ".mdl", StringComparison.OrdinalIgnoreCase ) == true )
				?? scripts.FirstOrDefault();
		}
	}

	internal SourceModelWeaponData[] GetWeaponData( string model )
	{
		using var files = AcquireIndex();
		return files.Weapons.GetValueOrDefault( model )?.ToArray();
	}
}
