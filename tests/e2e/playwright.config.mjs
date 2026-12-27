import {defineConfig} from '@playwright/test';
import {fileURLToPath} from 'node:url';
const reportPath=fileURLToPath(new URL(`../../.stage7/${process.env.STAGE7_RUN_ID}/playwright-report-${process.env.STAGE7_ITERATION??'1'}.json`,import.meta.url));
export default defineConfig({testDir:'./specs',workers:1,retries:0,timeout:120000,expect:{timeout:15000},reporter:[['list'],['json',{outputFile:reportPath}]],use:{headless:true,actionTimeout:15000,navigationTimeout:30000,timezoneId:'Asia/Bangkok',trace:'off',video:'off',screenshot:'off',viewport:{width:1440,height:1000}}});
