using System;
using Sandbox.ModelEditor.Nodes;

namespace Source1;

internal sealed class SourcePropData
{
	private readonly Dictionary<string, VmtNode> definitions = new( StringComparer.OrdinalIgnoreCase );

	internal void AddScript( IReadOnlyList<VmtNode> roots, string path )
	{
		if ( roots.Count != 1 || !roots[0].IsBlock )
			throw new InvalidDataException( $"{path}: expected one propdata block." );
		foreach ( var block in roots[0].Children )
		{
			if ( block.IsBlock )
				definitions.TryAdd( block.Name, block );
		}
	}

	internal (ModelPropData Prop, PhysGunInteractions PhysGun, PropDamageModifiers Modifiers) Read( IReadOnlyList<VmtNode> roots, string path, Action<string> report, bool hasAuthoredPieces = false )
	{
		PhysGunInteractions physGun = null;
		var interactions = roots.FirstOrDefault( node => node.IsBlock && node.Name.Equals( "physgun_interactions", StringComparison.OrdinalIgnoreCase ) );
		if ( interactions is not null && interactions.Values.TryGetValue( "preferred_carryangles", out var text ) && Angles.TryParse( text, out var angles ) )
			physGun = new() { PreferredCarryAngles = angles };
		var prop = roots.FirstOrDefault( node => node.IsBlock && node.Name.Equals( "prop_data", StringComparison.OrdinalIgnoreCase ) );
		if ( prop is null )
			return (null, physGun, null);

		var values = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		var bases = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var flammable = false;
		var fireResistant = false;
		var igniteAtHalfHealth = false;
		var resistLethalBlast = false;
		Apply( prop );
		foreach ( var block in roots )
			ReadInteractions( block );
		var parameters = new VmtParameters( values, path );
		var damage = parameters.Float( "explosive_damage", -1 );
		var radius = parameters.Float( "explosive_radius", -1 );
		if ( radius >= int.MaxValue )
			throw new InvalidDataException( $"{path}: explosive_radius exceeds Source's integer range." );
		if ( flammable && !igniteAtHalfHealth && !resistLethalBlast )
			report( $"{path}: fire gameplay was disabled because stock fire damages the mounted map hierarchy." );
		if ( !hasAuthoredPieces && parameters.Integer( "breakable_count" ) > 0
			&& !string.IsNullOrWhiteSpace( parameters.String( "breakable_model" ) ) )
			report( $"{path}: script-selected random breakable chunks are not supported." );

		var bullet = parameters.Float( "dmg.bullets", 1 );
		var club = parameters.Float( "dmg.club", 1 );
		var explosive = parameters.Float( "dmg.explosive", 1 );
		return (new ModelPropData
		{
			Health = parameters.Integer( "health", -1 ),
			Flammable = false,
			Explosive = damage > 0,
			ExplosionDamage = damage,
			ExplosionRadius = radius
		}, physGun, new PropDamageModifiers
		{
			Bullet = bullet, Club = club, Explosive = explosive, FireResistant = fireResistant,
			IgniteAtHalfHealth = flammable && igniteAtHalfHealth, ResistLethalBlast = flammable && resistLethalBlast,
			ExplosionType = parameters.String( "explosion_type" ), ExplosionDelay = parameters.Float( "explosion_delay" ),
			ExplosionBuildup = parameters.String( "explosion_buildup" )
		} );

		void Apply( VmtNode section )
		{
			if ( section.Values.TryGetValue( "base", out var name ) && !string.IsNullOrWhiteSpace( name ) )
			{
				if ( bases.Count >= 64 || !bases.Add( name ) )
					throw new InvalidDataException( $"{path}: cyclic propdata base '{name}'." );
				if ( !definitions.TryGetValue( name, out var parent ) )
					throw new InvalidDataException( $"{path}: missing propdata base '{name}'." );
				Apply( parent );
				bases.Remove( name );
			}
			foreach ( var entry in section.Values )
				values[entry.Key] = entry.Value;
			foreach ( var block in section.Children )
				ReadInteractions( block );
		}

		void ReadInteractions( VmtNode block )
		{
			if ( block.IsBlock && block.Name.Equals( "physgun_interactions", StringComparison.OrdinalIgnoreCase )
				&& block.Values.TryGetValue( "onlaunch", out var launch ) )
			{
				if ( launch.Equals( "spin_zaxis", StringComparison.OrdinalIgnoreCase ) )
					(physGun ??= new()).LaunchSpin = 5000;
				else if ( launch.Equals( "spin_none", StringComparison.OrdinalIgnoreCase ) )
					(physGun ??= new()).LaunchSpin ??= 0;
			}
			if ( !block.IsBlock || !block.Name.Equals( "fire_interactions", StringComparison.OrdinalIgnoreCase ) ) return;
			if ( block.Values.TryGetValue( "ignite", out var ignite ) )
				igniteAtHalfHealth = ignite.Equals( "halfhealth", StringComparison.OrdinalIgnoreCase );
			if ( block.Values.TryGetValue( "explosive_resist", out var resist ) )
				resistLethalBlast = resist.Equals( "yes", StringComparison.OrdinalIgnoreCase );
			if ( block.Values.TryGetValue( "flammable", out var value ) )
			{
				flammable = value.Equals( "yes", StringComparison.OrdinalIgnoreCase );
				fireResistant |= value.Equals( "no", StringComparison.OrdinalIgnoreCase );
			}
		}
	}
}
