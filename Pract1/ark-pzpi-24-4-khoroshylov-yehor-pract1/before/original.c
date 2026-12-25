#include <stdlib.h>
#include <stdio.h>
#include <errno.h>
#include <math.h>
int main(int n,char **v){
double a[64],s=0,x,y;
size_t k=0;
if(n<2||n>65){
fputs("Вимірів немає або їх забагато.\n",stderr);
return EXIT_FAILURE;}
for(int i=0;i<n-1;i++){
char *p;errno=0;
a[i]=strtod(v[i+1],&p);
if(errno==ERANGE||p==v[i+1]||*p!='\0'){
fputs("Некоректне число.\n",stderr);return EXIT_FAILURE;}
}
x=y=a[0];
for(int i=0;i<n-1;i++){
if(!isfinite(a[i])||a[i]<-50||a[i]>60){
fputs("Недопустиме вимірювання.\n",stderr);
return EXIT_FAILURE;}
if(a[i]<x)x=a[i];
if(a[i]>y)y=a[i];
if(a[i]<18||a[i]>26)k++;
s+=a[i]; /* Додаємо a[i] до s. */
}
printf("Мінімум %.2f °C\n",x);
printf("Максимум %.2f °C\n",y);
printf("Середнє %.2f °C\n",s/(n-1));
printf("Поза діапазоном %zu\n",k);
return EXIT_SUCCESS;}
