import {FontProvider} from '../components/Typography';
import {Stack} from 'expo-router';
export default function Layout(){return <FontProvider><Stack screenOptions={{headerShown:false}}/></FontProvider>;}
