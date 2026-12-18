using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Notifier
{
    public enum NotificationType
    {
        MessageSent,
        Approved,
        Rejected,
        Info,
        Revoked   // orange - access taken away (distinct from Rejected/red)
    }

}
