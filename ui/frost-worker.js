// Share the same crop and BGRA math with the fallback on older WebView2 builds.
import {makeSampler} from './frost.js';
const sample=makeSampler();
self.onmessage=({data:{ticket,image,options}})=>{
 try{self.postMessage({ticket,pixels:sample(image,options)})}
 catch{self.postMessage({ticket,pixels:''})}
 finally{image.close()}
};
