using System;
using GoldSrc.Maps;

namespace GoldSrc.DayOfDefeat;

[Hide]
public sealed class DemolitionTarget : MapEntity
{
	[Property] public BreakableBrush Brush { get; set; }
	[Property] public BBox Bounds { get; set; }
	[Property] public string RequiredGroup { get; set; }
	[Property] public string HudSprite { get; set; }
	[Property] public bool AlliesOnly { get; set; }
	[Property] public bool AxisOnly { get; set; }
	[Property] public float Fuse { get; set; }
	[Property] public Doo OnPlanted { get; set; }

	[Sync( SyncFlags.FromHost )] bool Armed { get; set; }
	TimeUntil _detonation;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Brush is not { IsValid: true, CanPlantCharge: true } ) return;

		if ( Armed )
		{
			if ( _detonation <= 0 ) Brush.DetonateCharge();
			return;
		}
		if ( !RoundState.IsPlaying( Map ) ) return;

		foreach ( var participant in Scene.GetAllComponents<DayOfDefeatPlayer>() )
		{
			if ( participant.Team is not (ObjectiveTeam.Allies or ObjectiveTeam.Axis) ||
				(AlliesOnly && participant.Team != ObjectiveTeam.Allies) ||
				(AxisOnly && participant.Team != ObjectiveTeam.Axis) ||
				participant.CarriedObjective is not { IsValid: true } item ||
				item.Carrier != participant || item.Group != RequiredGroup ||
				participant.GetComponent<PlayerController>() is not { Active: true } player ||
				MapState.PlayerVitals( player ) is not { Health: > 0 } ) continue;

			if ( !Touches( player ) ) continue;

			Armed = true;
			_detonation = Fuse;
			Fire( OnPlanted );
			if ( item.IsValid() ) item.Consume( participant );
			return;
		}
	}

	internal bool ShowsHintTo( PlayerController player ) =>
		Active && !Armed && Brush is { IsValid: true, CanPlantCharge: true } && Touches( player );

	bool Touches( PlayerController player )
	{
		// GoldSrc pads each entity's collision bounds by one unit for touch tests.
		var hull = player.BodyBox( MathF.Abs( player.WorldTransform.UniformScale ) ).Grow( 1 ) + player.WorldPosition;
		return Bounds.Transform( WorldTransform ).Grow( 1 ).Overlaps( hull );
	}

	internal void ResetRound() => Armed = false;
}
