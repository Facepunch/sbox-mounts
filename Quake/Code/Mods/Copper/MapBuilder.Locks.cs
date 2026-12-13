namespace Quake;

partial class MapBuilder
{
	private static readonly string[] CopperTargetKeys = ["target", "target2", "target3", "target4"];
	private readonly HashSet<string> copperItemTriggers = [];
	private readonly HashSet<string> copperLockNames = [];
	private readonly HashSet<string> copperLockOnlyNames = [];

	private void FindCopperLockTargets( BSP.File file )
	{
		var otherTargets = new HashSet<string>();
		foreach ( var entity in file.Entities )
		{
			var names = entity.TypeName == "target_lock" ? copperLockNames : otherTargets;
			foreach ( var key in CopperTargetKeys )
				if ( entity.GetString( key ) is { Length: > 0 } name )
				{
					names.Add( name );
					if ( entity.TypeName is not ("light" or "trap_shooter" or "target_drop" or "trap_spikeshooter")
						&& entity.GetString( "killtarget" ) != name ) copperItemTriggers.Add( name );
				}
		}
		copperLockOnlyNames.UnionWith( copperLockNames );
		copperLockOnlyNames.ExceptWith( otherTargets );
	}

	private void AddCopperLock( GameObject world, BSP.Entity entity )
	{
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldPosition = entity.Position };
		var control = go.AddComponent<Mods.Copper.TargetLock>();
		int flags = entity.SpawnFlags;
		control.StartsLocked = (flags & 1) != 0;
		control.LockOnly = (flags & 2) != 0;
		control.UnlockOnly = (flags & 4) != 0;
		RegisterInput( entity.TargetName, control, nameof( control.Activate ) );
		RegisterRemoval( entity.TargetName, control );
		wiring.Add( () =>
		{
			var exits = new HashSet<LevelExit>();
			var hurtFields = new HashSet<Mods.Copper.HurtField>();
			var triggers = new HashSet<MapTrigger>();
			var relays = new HashSet<Mods.Copper.TriggerRelay>();
			var doors = new HashSet<Mods.Copper.DoorLock>();
			var buttons = new HashSet<Mods.Copper.LockableButton>();
			var platforms = new HashSet<PlatformTrigger>();
			var starts = new HashSet<Mods.Copper.CoopStart>();
			var states = new HashSet<Mods.Copper.TargetState>();
			control.Corners = CopperDestinations( entity );
			foreach ( var key in CopperTargetKeys )
			{
				var name = entity.GetString( key );
				if ( string.IsNullOrEmpty( name ) || !inputs.TryGetValue( name, out var targets ) ) continue;
				foreach ( var target in targets )
				{
					if ( target.Target is LevelExit exit && exit.CopperField.IsValid() ) exits.Add( exit );
					if ( target.Target is Mods.Copper.HurtField hurt ) hurtFields.Add( hurt );
					if ( target.Target is MapTrigger trigger ) triggers.Add( trigger );
					if ( target.Target is Mods.Copper.TriggerRelay relay ) relays.Add( relay );
					if ( target.Target is Mods.Copper.DoorLock door ) doors.Add( door );
					if ( target.Target is Mods.Copper.LockableButton button ) buttons.Add( button );
					if ( target.Target is PlatformTrigger platform ) platforms.Add( platform );
					if ( target.Target is Mods.Copper.CoopStart start ) starts.Add( start );
					if ( target.Target is Mods.Copper.TargetState state ) states.Add( state );
				}
			}
			control.Exits = exits.ToArray();
			control.HurtFields = hurtFields.ToArray();
			control.Triggers = triggers.ToArray();
			control.Relays = relays.ToArray();
			control.Doors = doors.ToArray();
			control.Buttons = buttons.ToArray();
			control.Platforms = platforms.ToArray();
			control.Starts = starts.ToArray();
			control.States = states.ToArray();
		} );
	}

	private void AddCopperHurt( GameObject go, BSP.Entity entity )
	{
		var hurt = go.AddComponent<Mods.Copper.HurtField>();
		hurt.Field = go.GetComponent<BoxCollider>();
		int flags = entity.SpawnFlags;
		hurt.Lethal = (flags & 1) != 0;
		hurt.SuitProtects = (flags & 2) != 0;
		hurt.Field.Enabled = (flags & 4) == 0;
		hurt.IgnoreMonsters = (flags & 8) != 0;
		hurt.Damage = entity.GetFloat( "dmg" ) switch { 0 => 5, -1 => 0, var value => value };
		hurt.Interval = entity.GetFloat( "delay" ) switch { 0 => 1, var value => value };
		RegisterInput( entity.TargetName, hurt, nameof( hurt.Arm ) );
		RegisterRemoval( entity.TargetName, hurt );
	}

	private void AddCopperLockableButton( GameObject go, BSP.Entity entity, BSP.Model model )
	{
		var button = go.AddComponent<Mods.Copper.LockableButton>();
		button.Rest = go.LocalPosition;
		button.Pressed = button.Rest + go.LocalRotation * MoveDistance( entity, model, 4 );
		button.Speed = entity.GetFloat( "speed" );
		if ( button.Speed <= 0 ) button.Speed = 40;
		button.Wait = entity.GetFloat( "wait" );
		if ( button.Wait == 0 ) button.Wait = 1;
		button.HealthThreshold = entity.GetFloat( "health" );
		if ( button.HealthThreshold <= 0 )
		{
			button.Field = go.AddComponent<BoxCollider>();
			button.Field.IsTrigger = true;
			button.Field.Scale = model.Maxs - model.Mins + Vector3.One * 4;
		}
		if ( go.GetComponent<ModelRenderer>() is { Model.MaterialGroupCount: >= 2 } )
			button.Frame = go.AddComponent<SwitchableWall>();
		int sounds = entity.GetInt( "sounds" );
		var sample = sounds == 4 ? "sound/misc/trigger1.wav" : ButtonSounds.GetValueOrDefault( sounds );
		if ( sample is null && entity.GetString( "noise" ) is { Length: > 0 } custom ) sample = $"sound/{custom}";
		if ( sample is not null ) button.Sound = Host.AssetPath( PakDir, sample, "vsnd" );
		button.Message = entity.GetString( "message" );
		Wire( entity, action => button.Output = action, includeDelay: false );
		button.Delay = entity.GetFloat( "delay" );
		button.Map = runes;
		RegisterInput( entity.TargetName, button, nameof( button.Activate ), true );
	}
}
