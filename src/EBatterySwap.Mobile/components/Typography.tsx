import {createContext,useContext} from 'react';
import {StyleSheet,Text,TextInput,TouchableOpacity} from 'react-native';
import type {ButtonProps,TextInputProps,TextProps} from 'react-native';
import {useFonts} from 'expo-font';
import {BeVietnamPro_400Regular} from '@expo-google-fonts/be-vietnam-pro/400Regular';
import {BeVietnamPro_600SemiBold} from '@expo-google-fonts/be-vietnam-pro/600SemiBold';
import {BeVietnamPro_700Bold} from '@expo-google-fonts/be-vietnam-pro/700Bold';
import {theme} from '@ebs/shared';

const FontReady=createContext(false);
export function FontProvider({children}:{children:React.ReactNode}){
 const [loaded,error]=useFonts({BeVietnamPro_400Regular,BeVietnamPro_600SemiBold,BeVietnamPro_700Bold});
 // Login and the rest of the UI remain usable while fonts load or if font loading fails.
 return <FontReady.Provider value={loaded&&!error}>{children}</FontReady.Provider>;
}
export function AppText({style,...props}:TextProps){
 const ready=useContext(FontReady),weight=String(StyleSheet.flatten(style)?.fontWeight??'400');
 const family=weight==='bold'||Number(weight)>=700?'BeVietnamPro_700Bold':Number(weight)>=500?'BeVietnamPro_600SemiBold':'BeVietnamPro_400Regular';
 return <Text {...props} style={[ready?{fontFamily:family}:null,style]}/>;
}
export function AppTextInput({style,...props}:TextInputProps){const ready=useContext(FontReady);return <TextInput {...props} style={[ready?{fontFamily:'BeVietnamPro_400Regular'}:null,style]}/>;}
export function AppButton({title,onPress,disabled,color,accessibilityLabel,accessibilityHint,testID}:ButtonProps){
 return <TouchableOpacity accessibilityRole="button" accessibilityLabel={accessibilityLabel??title} accessibilityHint={accessibilityHint}
  accessibilityState={{disabled:!!disabled}} testID={testID} disabled={disabled} onPress={onPress}
  style={{padding:12,minHeight:44,alignItems:'center',justifyContent:'center',marginVertical:4,borderRadius:8,backgroundColor:disabled?'#8796aa':color??theme.primary}}>
  <AppText style={{fontWeight:'600',color:'white',textAlign:'center'}}>{title}</AppText>
 </TouchableOpacity>;
}
