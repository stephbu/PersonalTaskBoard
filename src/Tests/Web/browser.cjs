const {chromium}=require('playwright');

exports.launch=()=>{
 const channel=process.env.PTB_BROWSER_CHANNEL;
 if(channel&&!['chrome','msedge'].includes(channel))throw new Error('PTB_BROWSER_CHANNEL must be chrome or msedge; omit it for Chromium.');
 return chromium.launch({chromiumSandbox:true,...(channel?{channel}:{})});
};
