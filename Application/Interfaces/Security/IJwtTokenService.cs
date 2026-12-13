using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;

namespace Application.Interfaces.Security
{
    public interface IJwtTokenService
    {
        string GenerateToken(List<Claim> claims);
        string GenerateRefreshToken();
    }

}
