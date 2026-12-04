namespace Diesel;

public sealed partial class PaydayMount
{
	internal sealed record UnitMetadata( XmlNode Unit, string ObjectPath, XmlNode Object );
	readonly Dictionary<string, UnitMetadata> unitMetadata = new( StringComparer.Ordinal );
	readonly Dictionary<string, UnitEndurance> endurance = new( StringComparer.Ordinal );
	readonly Dictionary<string, (ScriptTable Root, XmlNode Object)?> sequenceManagers = new( StringComparer.Ordinal );
	readonly Dictionary<(string Unit, string Sequence), string[]> sequenceSounds = [];

	/// <summary>Shared, compatibility-repaired unit/object descriptions. Missing resources are cached.</summary>
	internal UnitMetadata GetUnitMetadata( string unit )
	{
		if ( string.IsNullOrEmpty( unit ) || Database is null ) return null;
		if ( unitMetadata.TryGetValue( unit, out var cached ) ) return cached;
		var units = Database.Units;
		if ( units.Unit( unit ) is not { } definition || units.ObjectPath( unit ) is not { } path ) return unitMetadata[unit] = null;
		return unitMetadata[unit] = units.Object( path ) is { } obj ? new( definition, path, obj ) : null;
	}

	/// <summary>A unit's damage rules, cached per unit.</summary>
	internal UnitEndurance GetEndurance( string unit )
	{
		if ( string.IsNullOrEmpty( unit ) || Database is null ) return null;
		if ( endurance.TryGetValue( unit, out var cached ) ) return cached;
		UnitEndurance result = null;
		try
		{
			if ( GetSequenceManager( unit ) is { } manager ) result = UnitEndurance.Read( manager.Root, manager.Object );
		}
		catch ( Exception e ) { Log.Warning( $"PAYDAY endurance {unit}: {e.Message}" ); }
		return endurance[unit] = result;
	}

	/// <summary>A unit's parsed sequence manager and object XML, or null. Cached per unit.</summary>
	internal (ScriptTable Root, XmlNode Object)? GetSequenceManager( string unit )
	{
		if ( string.IsNullOrEmpty( unit ) || Database is null ) return null;
		if ( sequenceManagers.TryGetValue( unit, out var cached ) ) return cached;
		(ScriptTable, XmlNode)? result = null;
		try
		{
			if ( GetUnitMetadata( unit )?.Object is { } obj && Database.Units.SequenceManager( obj ) is { } root )
				result = (root, obj);
		}
		catch ( Exception e ) { Log.Warning( $"PAYDAY sequence manager {unit}: {e.Message}" ); }
		return sequenceManagers[unit] = result;
	}

	/// <summary>Mounted sounds a unit sequence plays, restricted to registered events.</summary>
	internal string[] SequenceSoundPaths( string unit, string sequence )
	{
		if ( string.IsNullOrEmpty( sequence ) ) return [];
		if ( sequenceSounds.TryGetValue( (unit, sequence), out var cached ) ) return cached;
		string[] paths = GetSequenceManager( unit ) is { } manager
			? SequenceSounds.Read( manager.Root, sequence ).Select( SoundPath ).Where( p => p is not null ).ToArray() : [];
		return sequenceSounds[(unit, sequence)] = paths;
	}

	internal (string Open, string Close) DoorSoundPaths( string unit )
	{
		if ( GetSequenceManager( unit ) is not { } manager ) return (null, null);
		var (open, close) = SequenceSounds.DoorSounds( manager.Root );
		return (SoundPath( open ), SoundPath( close ));
	}

	void ClearUnits()
	{
		unitMetadata.Clear();
		endurance.Clear();
		sequenceManagers.Clear();
		sequenceSounds.Clear();
		UnitNames.Clear();
	}
}
