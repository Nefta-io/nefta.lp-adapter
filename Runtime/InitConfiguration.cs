using System;

namespace Nefta
{
    public class InitConfiguration
    {
        [Obsolete] public bool _skipOptimization;
        public string _nuid;
        public bool _isSessionOptimized;

        public InitConfiguration(Adapter.InitConfigurationDto dto)
        {
            if (dto != null)
            {
                _nuid = dto.nuid;
                _isSessionOptimized = dto.isSessionOptimized;
            }
        }
    }
}
