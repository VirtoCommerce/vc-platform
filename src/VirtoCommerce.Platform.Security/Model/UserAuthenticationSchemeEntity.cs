using System;
using System.ComponentModel.DataAnnotations;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Domain;
using VirtoCommerce.Platform.Core.Security.SignInMethods;

namespace VirtoCommerce.Platform.Security.Model;

public class UserAuthenticationSchemeEntity : AuditableEntity, IDataEntity<UserAuthenticationSchemeEntity, UserAuthenticationScheme>
{
    [Required]
    [StringLength(128)]
    public string UserId { get; set; }

    [Required]
    [StringLength(128)]
    public string Name { get; set; }

    public bool IsActive { get; set; }

    public virtual UserAuthenticationScheme ToModel(UserAuthenticationScheme model)
    {
        ArgumentNullException.ThrowIfNull(model);

        model.Id = Id;
        model.CreatedBy = CreatedBy;
        model.CreatedDate = CreatedDate;
        model.ModifiedBy = ModifiedBy;
        model.ModifiedDate = ModifiedDate;

        model.UserId = UserId;
        model.Name = Name;
        model.IsActive = IsActive;

        return model;
    }

    public virtual UserAuthenticationSchemeEntity FromModel(UserAuthenticationScheme model, PrimaryKeyResolvingMap pkMap)
    {
        ArgumentNullException.ThrowIfNull(model);

        pkMap.AddPair(model, this);

        Id = model.Id;
        CreatedBy = model.CreatedBy;
        CreatedDate = model.CreatedDate;
        ModifiedBy = model.ModifiedBy;
        ModifiedDate = model.ModifiedDate;

        UserId = model.UserId;
        Name = model.Name;
        IsActive = model.IsActive;

        return this;
    }

    public virtual void Patch(UserAuthenticationSchemeEntity target)
    {
        ArgumentNullException.ThrowIfNull(target);

        target.IsActive = IsActive;
    }
}
