using System;
using System.ComponentModel;

namespace MediaBrowser.Model.SyncPlay;

/// <inheritdoc />
public class SyncPlayGroupUpdate : GroupUpdate<GroupInfoDto>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SyncPlayGroupUpdate"/> class.
    /// </summary>
    /// <param name="groupId">The groupId.</param>
    /// <param name="data">The updated group info.</param>
    public SyncPlayGroupUpdate(Guid groupId, GroupInfoDto data) : base(groupId, data)
    {
    }

    /// <inheritdoc />
    [DefaultValue(GroupUpdateType.GroupUpdate)]
    public override GroupUpdateType Type => GroupUpdateType.GroupUpdate;
}
