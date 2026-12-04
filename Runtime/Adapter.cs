#if UNITY_EDITOR
using Nefta.Editor;
using Unity.Services.LevelPlay;
#elif UNITY_IOS
using System.Runtime.InteropServices;
using AOT;
#endif
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using Nefta.Events;
using UnityEngine;

namespace Nefta
{
    public class Adapter
    {
        public delegate void OnInsightsCallback(Insights insights);
        
        public enum AdType
        {
            Other = 0,
            Banner = 1,
            Interstitial = 2,
            Rewarded = 3
        }
        
        [Serializable]
        public class InitConfigurationDto
        {
            public bool skipOptimization;
            public bool isSessionOptimized;
            public string nuid;
            public float[] delays;
            public int firstResponseTimeoutInterstitialInMs;
            public int firstResponseTimeoutRewardedInMs;
            public int noDynamicResponseRetryInMs;
            public int noDefaultResponseRetryInMs;
        }
        
        public struct ExtParams
        {
            public const string TestGroup = "test_group";
            public const string AttributionSource = "attribution_source";
            public const string AttributionCampaign = "attribution_campaign";
            public const string AttributionAdset = "attribution_adset";
            public const string AttributionCreative = "attribution_creative";
            public const string AttributionIncentivized = "attribution_incentivized";
        }

        private const string _mediationProvider = "ironsource-levelplay";
        
        private class InsightRequest
        {
            public int _id;
            public IEnumerable<string> _insights;
            public OnInsightsCallback _callback;

            public InsightRequest(int id, OnInsightsCallback callback)
            {
                _id = id;
                _callback = callback;
            }
        }
        
#if UNITY_EDITOR
        private static NeftaPlugin _plugin;
#elif UNITY_IOS
        private delegate void OnReadyDelegate(string initConfig);
        private delegate void OnInsightsDelegate(int requestId, int adapterResponseType, string adapterResponse);

        [MonoPInvokeCallback(typeof(OnReadyDelegate))] 
        private static void OnReadyBridge(string initConfig) {
            IOnReady(initConfig);
        }

        [MonoPInvokeCallback(typeof(OnInsightsDelegate))] 
        private static void OnInsightsBridge(int requestId, int adapterResponseType, string adapterResponse) {
            IOnInsights(requestId, adapterResponseType, adapterResponse);
        }

        [DllImport ("__Internal")]
        private static extern void NeftaPlugin_EnableLogging(bool enable);

        [DllImport ("__Internal")]
        private static extern void NeftaPlugin_SetInterstitialLogic(bool isOptimized);

        [DllImport ("__Internal")]
        private static extern void NeftaPlugin_SetRewardedLogic(bool isOptimized);

        [DllImport ("__Internal")]
        private static extern void NeftaPlugin_SetHasUserConsent(bool hasUserConsent);

        [DllImport ("__Internal")]
        private static extern void NeftaPlugin_SetExtraParameter(string key, string value);

        [DllImport ("__Internal")]
        private static extern void NeftaPlugin_Init(string appId, string clientId, OnReadyDelegate onReady, OnInsightsDelegate onInsights, bool sendImpressions);

        [DllImport ("__Internal")]
        private static extern void NeftaPlugin_Record(int type, int category, int subCategory, string nameValue, long value, string customPayload);

        [DllImport ("__Internal")]
        private static extern void NeftaPlugin_OnExternalMediationRequest(string provider, int adType, string id, string requestedAdUnitId, double requestedFloorPrice, int requestId);

        [DllImport ("__Internal")]
        private static extern void NeftaPlugin_OnExternalMediationResponseAsString(string provider, string id, string id2, double revenue, string precision, int status, string providerStatus, string networkStatus, string network, string baseData);

        [DllImport ("__Internal")]
        private static extern void NeftaPlugin_OnExternalMediationImpressionAsString(bool isClick, string provider, string data, string id, string id2);

        [DllImport ("__Internal")]
        private static extern string NeftaPlugin_GetNuid(bool present);
        
        [DllImport ("__Internal")]
        private static extern void NeftaPlugin_GetInsights(int requestId, int insights, int previousRequestId);
        
        [DllImport ("__Internal")]
        private static extern void NeftaPlugin_SetOverride(string root);
#elif UNITY_ANDROID
        private static AndroidJavaClass _neftaPluginClass;
        private static AndroidJavaClass NeftaPluginClass {
            get
            {
                if (_neftaPluginClass == null)
                {
                    _neftaPluginClass = new AndroidJavaClass("com.nefta.sdk.NeftaPlugin");
                }
                return _neftaPluginClass;
            }
        }
        private static AndroidJavaObject _plugin;
#endif

        private static List<InsightRequest> _insightRequests;
        private static int _insightId;
        private static List<float> _delays;
        public static int FirstResponseTimeoutInterstitialMs;
        public static int FirstResponseTimeoutRewardedMs;
        public static int NoDynamicResponseRetryInMs;
        public static int NoDefaultResponseRetryInMs;

        private static SynchronizationContext _mainContext;
        private static Action<InitConfiguration> _onReady;
        private static readonly Dictionary<string, int> ConsecutiveAdFails = new Dictionary<string, int>();

        public static InitConfiguration InitConfiguration;
        public static bool IsLoggingEnabled;
        
        public static void EnableLogging(bool enable)
        {
            IsLoggingEnabled = enable;
#if UNITY_EDITOR
            NeftaPlugin.EnableLogging(enable);
#elif UNITY_IOS
            NeftaPlugin_EnableLogging(enable);
#elif UNITY_ANDROID
            NeftaPluginClass.CallStatic("EnableLogging", enable);
#endif
        }

        public static void InitWithAppId(string appId, Action<InitConfiguration> onReady, bool sendImpressions=true)
        {
            Init(appId, null, onReady, sendImpressions);
        }
        
        public static void InitWithClientId(string clientId, Action<InitConfiguration> onReady, bool sendImpressions=true)
        {
            Init(null, clientId, onReady, sendImpressions);
        }
        
        private static void Init(string appId, string clientId, Action<InitConfiguration> onReady, bool sendImpressions)
        {
            _mainContext = SynchronizationContext.Current;
            _onReady = onReady;
#if UNITY_EDITOR
            _plugin = NeftaPlugin.Init(appId, clientId, "unity-ironsource-levelplay", LevelPlay.PluginVersion);
            _plugin.Listener = new NeftaListener();
#elif UNITY_IOS
            NeftaPlugin_Init(appId, clientId, OnReadyBridge, OnInsightsBridge, sendImpressions);
#elif UNITY_ANDROID
            AndroidJavaClass unityClass = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            var unityActivity = unityClass.GetStatic<AndroidJavaObject>("currentActivity");

            AndroidJavaClass neftaAdapterClass = new AndroidJavaClass("com.ironsource.adapters.custom.nefta.NeftaCustomAdapter");
            _plugin = neftaAdapterClass.CallStatic<AndroidJavaObject>("UnityInit", unityActivity, appId, clientId, sendImpressions, new NeftaListener());
#endif
            _insightRequests = new List<InsightRequest>();
            _delays = new List<float>() { 2 };
        }

        public static void SetInterstitialLogic(bool isOptimized)
        {
#if UNITY_EDITOR
            NeftaPlugin.SetInterstitialLogic(isOptimized);
#elif UNITY_IOS
            NeftaPlugin_SetInterstitialLogic(isOptimized);
#elif UNITY_ANDROID
            NeftaPluginClass.CallStatic("SetInterstitialLogic", isOptimized);
#endif
        }

        public static void SetRewardedLogic(bool isOptimized)
        {
#if UNITY_EDITOR
            NeftaPlugin.SetRewardedLogic(isOptimized);
#elif UNITY_IOS
            NeftaPlugin_SetRewardedLogic(isOptimized);
#elif UNITY_ANDROID
            NeftaPluginClass.CallStatic("SetRewardedLogic", isOptimized);
#endif
        }

        public static void SetHasUserConsent(bool hasUserConsent)
        {
#if UNITY_EDITOR
            NeftaPlugin.SetHasUserConsent(hasUserConsent);
#elif UNITY_IOS
            NeftaPlugin_SetHasUserConsent(hasUserConsent);
#elif UNITY_ANDROID
            NeftaPluginClass.CallStatic("SetHasUserConsent", hasUserConsent);
#endif
        }

        public static void Record(GameEvent gameEvent)
        {
            var type = gameEvent._eventType;
            var category = gameEvent._category;
            var subCategory = gameEvent._subCategory;
            var name = gameEvent._name;
            var value = gameEvent._value;
            var customPayload = gameEvent._customString;
            Record(type, category, subCategory, name, value, customPayload);
        }
        
        internal static void Record(int type, int category, int subCategory, string name, long value, string customPayload)
        {
#if UNITY_EDITOR
            _plugin.Record(type, category, subCategory, name, value, customPayload);
#elif UNITY_IOS
            NeftaPlugin_Record(type, category, subCategory, name, value, customPayload);
#elif UNITY_ANDROID
            _plugin.Call("Record", type, category, subCategory, name, value, customPayload);
#endif
        }

        public static void OnExternalMediationRequest(Unity.Services.LevelPlay.LevelPlayBannerAd bannerAd, AdInsight usedInsight, double customBidFloor=-1)
        {
            if (customBidFloor < 0)
            {
                customBidFloor = usedInsight._floorPrice;
            }
            OnExternalMediationRequest(AdType.Banner, bannerAd.GetAdId(), bannerAd.GetAdUnitId(), usedInsight, customBidFloor);
        }
        public static void OnExternalMediationRequest(Unity.Services.LevelPlay.LevelPlayBannerAd bannerAd, double customBidFloor=-1)
        {
            OnExternalMediationRequest(AdType.Banner, bannerAd.GetAdId(), bannerAd.GetAdUnitId(), null, customBidFloor);
        }
        public static void OnExternalMediationRequest(Unity.Services.LevelPlay.LevelPlayInterstitialAd interstitialAd, AdInsight usedInsight, double customBidFloor=-1)
        {
            if (customBidFloor < 0)
            {
                customBidFloor = usedInsight._floorPrice;
            }
            OnExternalMediationRequest(AdType.Interstitial, interstitialAd.GetAdId(), interstitialAd.AdUnitId, usedInsight, customBidFloor);
        }
        public static void OnExternalMediationRequest(Unity.Services.LevelPlay.LevelPlayInterstitialAd interstitialAd, double customBidFloor=-1)
        {
            OnExternalMediationRequest(AdType.Interstitial, interstitialAd.GetAdId(), interstitialAd.AdUnitId, null, customBidFloor);
        }
        public static void OnExternalMediationRequest(Unity.Services.LevelPlay.LevelPlayRewardedAd rewardedAd, AdInsight usedInsight, double customBidFloor=-1)
        {
            if (customBidFloor < 0)
            {
                customBidFloor = usedInsight._floorPrice;
            }
            OnExternalMediationRequest(AdType.Rewarded, rewardedAd.GetAdId(), rewardedAd.AdUnitId, usedInsight, customBidFloor);
        }
        public static void OnExternalMediationRequest(Unity.Services.LevelPlay.LevelPlayRewardedAd rewardedAd, double customBidFloor=-1)
        {
            OnExternalMediationRequest(AdType.Rewarded, rewardedAd.GetAdId(), rewardedAd.AdUnitId, null, customBidFloor);
        }
        private static void OnExternalMediationRequest(AdType adType, string id, string adUnitId, AdInsight usedInsight, double requestedFloorPrice)
        {
            var requestId = -1;
            if (usedInsight != null)
            {
                requestId = usedInsight._requestId;
                requestedFloorPrice = usedInsight._floorPrice;
            }
#if UNITY_EDITOR
            _plugin.OnExternalMediationRequest(_mediationProvider, (int)adType, id, adUnitId, requestedFloorPrice, requestId);
#elif UNITY_IOS
            NeftaPlugin_OnExternalMediationRequest(_mediationProvider, (int)adType, id, adUnitId, requestedFloorPrice, requestId);
#elif UNITY_ANDROID
            _plugin.CallStatic("OnExternalMediationRequest", _mediationProvider, (int)adType, id, adUnitId, requestedFloorPrice, requestId);
#endif
        }
        
        /// <summary>
        /// Should be called when LevelPlay loads any ad (LevelPlay[AdType]Ad.OnAdLoaded)
        /// </summary>
        /// <param name="adType">Ad format of the loaded ad</param>
        /// <param name="usedInsight">Insights that were used</param>
        /// <param name="requestedFloorPrice">Floor price that was actually used in the ad request</param>
        /// <param name="adInfo">Loaded LevelPlay Ad instance data</param>
        public static void OnExternalMediationRequestLoaded(Unity.Services.LevelPlay.LevelPlayAdInfo adInfo)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"adNetwork\":\"");
            sb.Append(JavaScriptStringEncode(adInfo.AdNetwork));
            sb.Append("\"}");
            OnExternalMediationResponse(adInfo.AdId, adInfo.AuctionId, adInfo.Revenue ?? 0, adInfo.Precision, 1, null, null, adInfo.AdNetwork, sb.ToString(), adInfo.AdUnitId);
        }
        
        /// <summary>
        /// Should be called when LevelPlay fails to loads any ad (LevelPlay[AdType]Ad.OnAdLoadFailed)
        /// </summary>
        /// <param name="adType">Ad format of the requested ad</param>
        /// <param name="usedInsight">Insights that were used</param>
        /// <param name="requestedFloorPrice">Floor price that was actually used in the ad request</param>
        /// <param name="error">Loaded ad load error</param>
        public static void OnExternalMediationRequestFailed(Unity.Services.LevelPlay.LevelPlayAdError error)
        {
            var status = 0;
            if (error.ErrorCode == 509 || error.ErrorCode == 606 || error.ErrorCode == 706 || error.ErrorCode == 1058 || error.ErrorCode == 1158)
            {
                status = 2;
            }
            OnExternalMediationResponse(error.AdId, null, -1, null, status, error.ErrorCode.ToString(CultureInfo.InvariantCulture), null, null, null, error.AdUnitId);
        }
        
        private static void OnExternalMediationResponse(string id, string id2, double revenue, string precision, int status, string providerStatus, string networkStatus, string network, string data, string adUnitId)
        {
            if (!string.IsNullOrEmpty(adUnitId))
            {
                if (status == 1)
                {
                    ConsecutiveAdFails[adUnitId] = 0;
                }
                else if (ConsecutiveAdFails.TryGetValue(adUnitId, out var count))
                {
                    ConsecutiveAdFails[adUnitId] = count + 1;
                }
                else
                {
                    ConsecutiveAdFails[adUnitId] = 1;
                }
            }
#if UNITY_EDITOR
            _plugin.OnExternalMediationResponseAsString(_mediationProvider, id, id2, revenue, precision, status, providerStatus, networkStatus, network, data);
#elif UNITY_IOS
            NeftaPlugin_OnExternalMediationResponseAsString(_mediationProvider, id, id2, revenue, precision, status, providerStatus, networkStatus, network, data);
#elif UNITY_ANDROID
            _plugin.CallStatic("OnExternalMediationResponseAsString", _mediationProvider, id, id2, revenue, precision, status, providerStatus, networkStatus, network, data);
#endif
        }

        /// <summary>
        /// In Case it's not automatically linked on native in Adapter Init, use this for impression tracking
        /// </summary>
        /// <param name="impression"></param>
        public static void OnLevelPlayImpression(Unity.Services.LevelPlay.LevelPlayImpressionData impression)
        {
            OnLevelPlayImpression(false, impression.AllData, null, impression.AuctionId);
        }

        public static void OnLevelPlayClick(Unity.Services.LevelPlay.LevelPlayAdInfo adInfo)
        {
            var revenue = (adInfo.Revenue ?? 0).ToString(CultureInfo.InvariantCulture);
            var adUnitId = JavaScriptStringEncode(adInfo.AdUnitId);
            var precision = adInfo.Precision;
            var data = "{\"adFormat\":\""+ adInfo.AdFormat + "\",\"adNetwork\":\""+ JavaScriptStringEncode(adInfo.AdNetwork) +"\",\"revenue\":"+ revenue + ",\"precision\":\""+ precision + "\",\"mediationAdUnitId\":\""+ adUnitId +"\"}";
            OnLevelPlayImpression(true, data, adInfo.AdId, null);
        }
        
        private static void OnLevelPlayImpression(bool isClick, string data, string id, string id2)
        {
            OnExternalMediationImpression(isClick, _mediationProvider, data, id, id2);
        }
        
        private static void OnExternalMediationImpression(bool isClick, string provider, string data, string id, string id2)
        {
#if UNITY_EDITOR
            _plugin.OnExternalMediationImpressionAsString(isClick, provider, data, id, id2);
#elif UNITY_IOS
            NeftaPlugin_OnExternalMediationImpressionAsString(isClick, provider, data, id, id2);
#elif UNITY_ANDROID
            _plugin.CallStatic("OnExternalMediationImpressionAsString", isClick, provider, data, id, id2);
#endif
        }
        
        public static void GetInsights(int insights, AdInsight previousInsight, OnInsightsCallback callback)
        {
            var id = 0;
            var previousRequestId = -1;
            if (previousInsight != null)
            {
                previousRequestId = previousInsight._requestId;
            }
            lock (_insightRequests)
            {
                id = _insightId;
                var request = new InsightRequest(id, callback);
                _insightRequests.Add(request);
                _insightId++;
            }

#if UNITY_EDITOR
            _plugin.GetInsights(id, insights, previousRequestId);
#elif UNITY_IOS
            NeftaPlugin_GetInsights(id, insights, previousRequestId);
#elif UNITY_ANDROID
            _plugin.Call("GetInsightsBridge", id, insights, previousRequestId);
#endif
        }

        public static float GetRetryDelayInSeconds(AdInsight insight, string adUnitId)
        {
            var consecutiveFails = 1;
            if (insight != null) {
                if (insight._delay > 0) {
                    return insight._delay;
                }
                consecutiveFails = insight._auctionId;
            }
            else
            {
                ConsecutiveAdFails.TryGetValue(adUnitId, out consecutiveFails);
            }
            var delayIndex = consecutiveFails - 1;
            if (delayIndex < 0) {
                delayIndex = 0;
            } else if (delayIndex >= _delays.Count) {
                delayIndex = _delays.Count -1;
            }
            return _delays[delayIndex];
        }
        
        public static string GetNuid(bool present)
        {
            string nuid = null;
#if UNITY_EDITOR
            nuid = _plugin.GetNuid(present);
#elif UNITY_IOS
            nuid = NeftaPlugin_GetNuid(present);
#elif UNITY_ANDROID
            nuid = _plugin.Call<string>("GetNuid", present);
#endif
            return nuid;
        }
        
        public static void SetExtraParameter(string key, string value)
        {
#if UNITY_EDITOR
            NeftaPlugin.SetExtraParameter(key, value);
#elif UNITY_IOS
            NeftaPlugin_SetExtraParameter(key, value);
#elif UNITY_ANDROID
            NeftaPluginClass.CallStatic("SetExtraParameter", key, value);
#endif
        }
                
        public static void SetOverride(string root) 
        {
#if UNITY_EDITOR
            NeftaPlugin.SetOverride(root);
#elif UNITY_IOS
            NeftaPlugin_SetOverride(root);
#elif UNITY_ANDROID
            NeftaPluginClass.CallStatic("SetOverride", root);
#endif
        }
        
        internal static void IOnReady(string initConfig)
        {
            _mainContext.Post(_ =>
            {
                InitConfigurationDto initDto = null;
                try
                {
                    initDto = JsonUtility.FromJson<InitConfigurationDto>(initConfig);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[NeftaPlugin] IOnReady error: " + e.Message);
                }
                
                _delays.Clear();
                if (initDto != null)
                {
                    if (initDto.delays != null)
                    {
                        foreach (var delay in initDto.delays)
                        {
                            _delays.Add(delay);
                        }
                    }

                    FirstResponseTimeoutInterstitialMs = initDto.firstResponseTimeoutInterstitialInMs;
                    FirstResponseTimeoutRewardedMs = initDto.firstResponseTimeoutRewardedInMs;
                    NoDynamicResponseRetryInMs = initDto.noDynamicResponseRetryInMs;
                    NoDefaultResponseRetryInMs = initDto.noDefaultResponseRetryInMs;
                }
                if (_delays.Count == 0)
                {
                    _delays.Add(2);
                }

                InitConfiguration = new InitConfiguration(initDto);
                if (_onReady != null)
                {
                    _onReady.Invoke(InitConfiguration);
                }
            }, null);
        }
        
        internal static void IOnInsights(int id, int adapterResponseType, string adapterResponse)
        {
            _mainContext.Post(_ =>
            {
                lock (_insightRequests)
                {
                    for (var i = _insightRequests.Count - 1; i >= 0; i--)
                    {
                        var insightRequest = _insightRequests[i];
                        if (insightRequest._id == id)
                        {
                            var insights = new Insights(adapterResponseType, adapterResponse);
                            insightRequest._callback(insights);
                            _insightRequests.RemoveAt(i);
                            break;
                        }
                    }
                }
            }, null);
        }
        
        private static string JavaScriptStringEncode(string value)
        {
            if (value == null)
            {
                return null;
            }
            var len = value.Length;
            var needEncode = false;
            char c;
            for (var i = 0; i < len; i++)
            {
                c = value [i];

                if (c >= 0 && c <= 31 || c == 34 || c == 39 || c == 60 || c == 62 || c == 92)
                {
                    needEncode = true;
                    break;
                }
            }

            if (!needEncode)
            {
                return value;
            }
            
            var sb = new StringBuilder();
            for (var i = 0; i < len; i++)
            {
                c = value [i];
                if (c >= 0 && c <= 7 || c == 11 || c >= 14 && c <= 31 || c == 39 || c == 60 || c == 62)
                {
                    sb.AppendFormat ("\\u{0:x4}", (int)c);
                }
                else switch ((int)c)
                {
                    case 8:
                        sb.Append ("\\b");
                        break;

                    case 9:
                        sb.Append ("\\t");
                        break;

                    case 10:
                        sb.Append ("\\n");
                        break;

                    case 12:
                        sb.Append ("\\f");
                        break;

                    case 13:
                        sb.Append ("\\r");
                        break;

                    case 34:
                        sb.Append ("\\\"");
                        break;

                    case 92:
                        sb.Append ("\\\\");
                        break;

                    default:
                        sb.Append (c);
                        break;
                }
            }
            return sb.ToString ();
        }
    }
}