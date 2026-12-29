namespace HubDisplaySwitch.Services.HubControl;

/// <summary>What Windows says about a hub a setup turns off.</summary>
public enum HubState
{
    /// <summary>Not plugged into the port it was chosen on.</summary>
    Absent,

    /// <summary>Working.</summary>
    On,

    /// <summary>Stopped in place, as this app turns a hub off.</summary>
    Off,

    /// <summary>On its way from one to the other.</summary>
    Changing,

    /// <summary>Disabled in Device Manager, or not working: left alone.</summary>
    Unavailable,
}

/// <summary>Why a hub isn't the way the active setup wants it.</summary>
public enum HubProblem
{
    /// <summary>Turning it off would leave no other keyboard and mouse, so it was left on.</summary>
    NoOtherInputs,

    /// <summary>It didn't turn off: no permission, or something on it is in use.</summary>
    StayedOn,

    /// <summary>It didn't come back on.</summary>
    StayedOff,
}
