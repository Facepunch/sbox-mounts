using System;
using System.Collections.Generic;
using System.Linq;
using DeadRising.Formats.Models;
using Sandbox;

namespace DeadRising.Mount;

/// <summary>The warehouse corridor crosses the roof deck at the same height. The original
/// room change removes the other side of the door, including its floor and walls.</summary>
public sealed class WarehouseView : Component
{
	readonly HashSet<Guid> _onRoof = new();
	readonly List<(ModelRenderer Model, bool Roof)> _models = new();
	readonly List<(ModelCollider Solid, bool Roof)> _solids = new();
	bool? _showRoof;

	internal void Enter( PlayerController player, string area )
	{
		if ( area == "s231" ) _onRoof.Add( player.GameObject.Id );
		else _onRoof.Remove( player.GameObject.Id );
	}

	protected override void OnStart()
	{
		foreach ( var root in Scene.GetAllObjects( false ) )
		{
			// The mall's indoor ceiling extends past the south parapet. Its
			// dark underside cuts across the open sky from the service stairs.
			// Leave the shared sky dome, exterior and mall collision in place.
			if ( root.Name == "s200_00" && root.Parent?.Name == "s200" )
			{
				if ( root.GetComponent<ModelRenderer>() is { } inside ) _models.Add( (inside, false) );
				continue;
			}
			if ( root.Name is not ("s230" or "s231_03") ) continue;
			bool roof = root.Name == "s231_03";
			foreach ( var model in root.Components.GetAll<ModelRenderer>( FindMode.EnabledInSelfAndDescendants ) )
				_models.Add( (model, roof) );
			foreach ( var solid in root.Components.GetAll<ModelCollider>( FindMode.EnabledInSelfAndDescendants ) )
				_solids.Add( (solid, roof) );
		}
	}

	static bool AtRoof( Vector3 feet, bool entered = false ) =>
		AreaDoors.AtWarehouseRoof( new( feet.x, feet.y, feet.z ), entered );

	protected override void OnPreRender()
	{
		if ( Scene.Camera is not { } camera ) return;
		var eye = camera.WorldPosition;
		float nearest = 200;
		bool showRoof = AtRoof( eye - Vector3.Up * 60 );
		bool roofOccupied = false, warehouseOccupied = false;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			var feet = player.WorldPosition;
			bool roof = AtRoof( feet, _onRoof.Contains( player.GameObject.Id ) );
			if ( roof ) roofOccupied = true;
			else warehouseOccupied = true;
			float distance = eye.Distance( player.EyePosition );
			if ( distance >= nearest || player.IsProxy ) continue;
			nearest = distance;
			showRoof = roof;
		}
		if ( _showRoof != showRoof )
		{
			_showRoof = showRoof;
			foreach ( var (model, roof) in _models )
				if ( model.IsValid() ) model.Enabled = roof == showRoof;
		}
		// A spectator camera must never remove the floor from under a player.
		foreach ( var (solid, roof) in _solids )
		{
			bool needed = roof ? roofOccupied : warehouseOccupied;
			if ( !roofOccupied && !warehouseOccupied ) needed = roof == showRoof;
			if ( solid.IsValid() && solid.Enabled != needed ) solid.Enabled = needed;
		}
	}

	protected override void OnDisabled()
	{
		foreach ( var (model, _) in _models ) if ( model.IsValid() ) model.Enabled = true;
		foreach ( var (solid, _) in _solids ) if ( solid.IsValid() ) solid.Enabled = true;
		_showRoof = null;
	}
}
