using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BusinessLogic.DTOs.Auth
{
    public class RefreshTokenDto
    {
        [Required]
        public string RefreshToken { get; set; } = string.Empty;

        /// <summary>Batch 56: همان DeviceId نشست؛ اگر بفرستید و با نشست نخواند، 401 و نشست باطل می‌شود.</summary>
        public string? DeviceId { get; set; }
    }
}
